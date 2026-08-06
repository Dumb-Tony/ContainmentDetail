using System;
using System.Collections.Generic;
using ContainmentDetail.Core.Anomaly;
using ContainmentDetail.Core.Sim;
using Newtonsoft.Json.Linq;

namespace ContainmentDetail.Runtime.Content
{
    /// <summary>
    /// Parses `content/anomalies/*.json` into a Core anomaly definition.
    ///
    /// Same posture as <see cref="EquipmentContent"/>: Core trusts validated
    /// data completely, so everything that can be wrong with a file is wrong
    /// here, loudly, before it gets near the simulation (GDD 20.8 step 2,
    /// "validate references, ranges, required licensing fields"). An
    /// anomaly that half-loaded would be worse than one that refused — its
    /// missing triggers are exactly the rules the crew is betting their
    /// procedure on.
    ///
    /// Only what the runtime executes is read: states (with speeds), triggers
    /// (with their `when` senses), and the derived gradient threshold. The
    /// presentation, evidence and procedure sections are authored truth for
    /// other systems and other milestones; ignoring them here is not blessing
    /// them — the schema still governs the whole file.
    /// </summary>
    public static class AnomalyContent
    {
        public static AnomalyDefinition Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("anomaly content is empty");

            var root = JObject.Parse(json);

            string id = ContentParsing.RequireId(root["id"]?.Value<string>(), "anomaly");

            if (root["contentRevision"]?.Value<string>() is not { Length: > 0 } revision)
                throw new ArgumentException($"anomaly '{id}' has no contentRevision");

            var states = ParseStates(root, id);
            var triggers = ParseTriggers(root, id, states);
            var capabilities = ParseCapabilities(root, states);
            float gradientBlock = DeriveGradientBlock(triggers, id);

            // A gradient-below release authored ABOVE the fence threshold is
            // satisfied at the bank point while the fence fully holds — the
            // release becomes an unconditional timer and the anomaly
            // oscillates bank/release forever, pumping pressure while the
            // crew's containment works perfectly. Refused here because no
            // runtime behaviour is the right answer to that content.
            foreach (var trigger in triggers)
                if (trigger.When.Kind == SenseKind.GradientBelow &&
                    trigger.When.ThresholdCelsius > gradientBlock)
                    throw new ArgumentException(
                        $"trigger '{trigger.Id}' releases at {trigger.When.ThresholdCelsius}C, " +
                        $"above the {gradientBlock}C fence — the release would fire while the fence holds");

            return new AnomalyDefinition
            {
                Id = id,
                ContentRevision = revision,
                States = states,
                Triggers = triggers,
                Capabilities = capabilities,
                GradientBlockC = gradientBlock,
            };
        }

        /// <summary>
        /// Only capabilities that author an applies[] list compile into
        /// runtime defs; the rest (drain-battery, ice-surface) stay authored
        /// truth in the ignored set until their systems exist — a capability
        /// that half-ran would be worse than one that visibly does not run.
        /// </summary>
        static readonly string[] KnownCapabilityKeys =
        {
            "id", "availableInStates", "effect", "rangeMetres", "cooldownMs",
            "latencyToleranceMs", "compounding", "applies", "counterableBy",
        };

        static List<AnomalyCapabilityDef> ParseCapabilities(JObject root, List<AnomalyStateDef> states)
        {
            var capabilities = new List<AnomalyCapabilityDef>();
            if (root["capabilities"] is not JArray array) return capabilities;

            var stateIds = new HashSet<string>();
            foreach (var state in states) stateIds.Add(state.Id);

            var seen = new HashSet<string>();
            foreach (var token in array)
            {
                // The ParseWhen lesson, applied here: a misspelled
                // "coolDownMs" silently zero would land a contact every
                // window instead of every three seconds. Unknown keys refuse
                // on EVERY capability — the no-applies ones too, because a
                // typo'd "applies" key is how a wound capability silently
                // becomes decorative.
                if (token is JObject capabilityObject)
                    foreach (var property in capabilityObject.Properties())
                        if (Array.IndexOf(KnownCapabilityKeys, property.Name) < 0)
                            throw new ArgumentException(
                                $"capability '{token["id"]?.Value<string>() ?? "(unnamed)"}' " +
                                $"has unknown key '{property.Name}'");

                var appliesToken = token["applies"];
                if (appliesToken == null) continue;

                // Present-but-wrong-type is not the ignored set; it is a
                // mistake wearing the ignored set's coat.
                if (appliesToken is not JArray appliesArray)
                    throw new ArgumentException(
                        $"capability '{token["id"]?.Value<string>() ?? "(unnamed)"}' " +
                        "applies must be an array");

                string id = ContentParsing.RequireId(token["id"]?.Value<string>(), "capability");
                if (!seen.Add(id))
                    throw new ArgumentException($"duplicate capability id '{id}'");

                if (appliesArray.Count == 0)
                    throw new ArgumentException(
                        $"capability '{id}' authors an empty applies — remove the key or say what it does");

                var stateList = new List<string>();
                if (token["availableInStates"] is JArray statesArray)
                    foreach (var stateToken in statesArray)
                    {
                        string stateId = stateToken.Value<string>();
                        if (stateId == null || !stateIds.Contains(stateId))
                            throw new ArgumentException(
                                $"capability '{id}' names unknown state '{stateId ?? "(null)"}'");
                        stateList.Add(stateId);
                    }
                if (stateList.Count == 0)
                    throw new ArgumentException($"capability '{id}' has no availableInStates");

                float range = token["rangeMetres"]?.Value<float>() ?? 0f;
                if (float.IsNaN(range) || float.IsInfinity(range) || range <= 0f)
                    throw new ArgumentException($"capability '{id}' has invalid rangeMetres '{range}'");

                int cooldownMs = ParseNonNegativeMs(token["cooldownMs"], $"capability '{id}'", "cooldownMs");

                var applies = new List<ConditionApplication>(appliesArray.Count);
                var appliedKinds = new HashSet<ConditionKind>();
                foreach (var applyToken in appliesArray)
                {
                    var application = new ConditionApplication(
                        ParseCondition(applyToken["condition"]?.Value<string>(), id),
                        ParseSeverity(applyToken["severity"]?.Value<string>(), id));

                    // Two entries with the same kind share a SourceId, so the
                    // second would Find the condition the first just created
                    // and compound it INSIDE one landed contact — a first
                    // touch jumping straight past the authored severity.
                    if (!appliedKinds.Add(application.Kind))
                        throw new ArgumentException(
                            $"capability '{id}' applies the same condition twice");

                    applies.Add(application);
                }

                capabilities.Add(new AnomalyCapabilityDef
                {
                    Id = id,
                    AvailableInStateIds = stateList,
                    RangeMetres = range,
                    CooldownTicks = (int)Math.Ceiling(
                        cooldownMs * (double)SimConfig.TickHz / 1000.0 - 1e-6),
                    WindowTicks = ComputeWindowTicks(
                        0f,
                        ParseNonNegativeMs(token["latencyToleranceMs"], $"capability '{id}'", "latencyToleranceMs"),
                        $"capability '{id}'"),
                    Compounding = token["compounding"]?.Value<bool>() ?? false,
                    Applies = applies,
                });
            }

            return capabilities;
        }

        /// <summary>
        /// GDD 9.3's condition list, kebab to compiled — the same closed-map
        /// shape as the sense vocabulary, for the same reason: content names
        /// quantities and picks from vocabularies; it never invents systems.
        /// </summary>
        static ConditionKind ParseCondition(string condition, string capabilityId) => condition switch
        {
            "physical-trauma" => ConditionKind.PhysicalTrauma,
            "bleeding" => ConditionKind.Bleeding,
            "mobility-injury" => ConditionKind.MobilityInjury,
            "exposure" => ConditionKind.Exposure,
            "cognitive-stress" => ConditionKind.CognitiveStress,
            "anomaly-specific" => ConditionKind.AnomalySpecific,
            _ => throw new ArgumentException(
                $"capability '{capabilityId}' applies unknown condition '{condition ?? "(missing)"}'"),
        };

        static ConditionSeverity ParseSeverity(string severity, string capabilityId) => severity switch
        {
            "minor" => ConditionSeverity.Minor,
            "serious" => ConditionSeverity.Serious,
            "critical" => ConditionSeverity.Critical,
            _ => throw new ArgumentException(
                $"capability '{capabilityId}' applies unknown severity '{severity ?? "(missing)"}'"),
        };

        static List<AnomalyStateDef> ParseStates(JObject root, string anomalyId)
        {
            if (root["states"] is not JArray stateArray || stateArray.Count < 2)
                throw new ArgumentException($"anomaly '{anomalyId}' needs at least two states");

            var seen = new HashSet<string>();
            var states = new List<AnomalyStateDef>(stateArray.Count);

            foreach (var token in stateArray)
            {
                string id = ContentParsing.RequireId(token["id"]?.Value<string>(), "state");
                if (!seen.Add(id))
                    throw new ArgumentException($"duplicate state id '{id}'");

                float speed = token["speedMps"]?.Value<float>() ?? 0f;
                if (float.IsNaN(speed) || float.IsInfinity(speed) || speed < 0f)
                    throw new ArgumentException($"state '{id}' has invalid speedMps '{speed}'");

                states.Add(new AnomalyStateDef
                {
                    Id = id,
                    Kind = ContentParsing.ParseEnum<AnomalyStateKind>(
                        token["kind"]?.Value<string>(), $"state {id}", "kind"),
                    SpeedMps = speed,
                });
            }

            return states;
        }

        static List<AnomalyTriggerDef> ParseTriggers(
            JObject root, string anomalyId, List<AnomalyStateDef> states)
        {
            if (root["triggers"] is not JArray triggerArray || triggerArray.Count == 0)
                throw new ArgumentException($"anomaly '{anomalyId}' has no triggers");

            var stateIds = new HashSet<string>();
            foreach (var state in states) stateIds.Add(state.Id);

            var seen = new HashSet<string>();
            var triggers = new List<AnomalyTriggerDef>(triggerArray.Count);

            foreach (var token in triggerArray)
            {
                string id = ContentParsing.RequireId(token["id"]?.Value<string>(), "trigger");
                if (!seen.Add(id))
                    throw new ArgumentException($"duplicate trigger id '{id}'");

                string from = token["from"]?.Value<string>();
                if (from == null)
                    throw new ArgumentException($"trigger '{id}' has no from");
                if (from != "*" && !stateIds.Contains(from))
                    throw new ArgumentException(
                        $"trigger '{id}' from-state '{from}' does not exist");

                string to = token["to"]?.Value<string>();
                if (to == null || !stateIds.Contains(to))
                    throw new ArgumentException(
                        $"trigger '{id}' to-state '{to ?? "(missing)"}' does not exist");

                // A self-transition never changes state but fires forever:
                // pressure pumped every window, the transition log unbounded,
                // and every other counter reset each time it fires. No
                // authored anomaly means that; refusing beats simulating it.
                if (to == from)
                    throw new ArgumentException(
                        $"trigger '{id}' is a self-transition ('{from}' to '{to}')");

                triggers.Add(new AnomalyTriggerDef
                {
                    Id = id,
                    FromStateId = from == "*" ? null : from,
                    ToStateId = to,
                    When = ParseWhen(token["when"] as JObject, id, out float sustainSeconds),
                    WindowTicks = ComputeWindowTicks(
                        sustainSeconds,
                        ParseNonNegativeMs(token["latencyToleranceMs"], $"trigger '{id}'", "latencyToleranceMs"),
                        $"trigger '{id}'"),
                    PressureDelta = ParsePressureDelta(token["pressureDelta"], id),
                });
            }

            return triggers;
        }

        /// <summary>
        /// The closed sense vocabulary. A key may name a QUANTITY, never an
        /// OPERATOR — and a quantity a sense does not read is refused too,
        /// because a number that does nothing is a lie the next author
        /// believes.
        /// </summary>
        static readonly string[] KnownWhenKeys =
            { "sense", "radiusMetres", "thresholdCelsius", "sustainSeconds", "itemId" };

        static SenseParams ParseWhen(JObject when, string triggerId, out float sustainSeconds)
        {
            if (when == null)
                throw new ArgumentException($"trigger '{triggerId}' has no when");

            // The schema says additionalProperties:false and nothing else
            // enforces the schema at load, so the parser must. The stake is
            // not tidiness: a misspelled "sustainSecconds" is silently zero,
            // and the window quietly collapses to the latency floor — a
            // four-second wake becoming a 1.2-second one with no error.
            foreach (var property in when.Properties())
                if (Array.IndexOf(KnownWhenKeys, property.Name) < 0)
                    throw new ArgumentException(
                        $"trigger '{triggerId}' when has unknown key '{property.Name}'");

            var kind = ParseSense(when["sense"]?.Value<string>(), triggerId);

            sustainSeconds = when["sustainSeconds"]?.Value<float>() ?? 0f;
            if (float.IsNaN(sustainSeconds) || float.IsInfinity(sustainSeconds) || sustainSeconds < 0f)
                throw new ArgumentException(
                    $"trigger '{triggerId}' has invalid sustainSeconds '{sustainSeconds}'");

            float? radius = when["radiusMetres"]?.Value<float>();
            float? threshold = when["thresholdCelsius"]?.Value<float>();
            string itemId = when["itemId"]?.Value<string>();

            bool wantsRadius = kind is SenseKind.HeatWithin
                or SenseKind.StrongestHeatWithin or SenseKind.EnclosedBy;
            bool wantsThreshold = kind is SenseKind.PathBlockedByGradient
                or SenseKind.GradientBelow;
            bool wantsItem = kind is SenseKind.EnclosedBy;

            if (wantsRadius != radius.HasValue)
                throw new ArgumentException(wantsRadius
                    ? $"trigger '{triggerId}' sense needs radiusMetres"
                    : $"trigger '{triggerId}' sense does not read radiusMetres");
            if (wantsThreshold != threshold.HasValue)
                throw new ArgumentException(wantsThreshold
                    ? $"trigger '{triggerId}' sense needs thresholdCelsius"
                    : $"trigger '{triggerId}' sense does not read thresholdCelsius");
            if (wantsItem != (itemId != null))
                throw new ArgumentException(wantsItem
                    ? $"trigger '{triggerId}' sense needs itemId"
                    : $"trigger '{triggerId}' sense does not read itemId");

            if (radius.HasValue &&
                (float.IsNaN(radius.Value) || float.IsInfinity(radius.Value) || radius.Value <= 0f))
                throw new ArgumentException($"trigger '{triggerId}' has invalid radiusMetres '{radius}'");
            if (threshold.HasValue &&
                (float.IsNaN(threshold.Value) || float.IsInfinity(threshold.Value) || threshold.Value <= 0f))
                throw new ArgumentException($"trigger '{triggerId}' has invalid thresholdCelsius '{threshold}'");
            if (itemId != null) ContentParsing.RequireId(itemId, $"trigger '{triggerId}' item");

            return new SenseParams(kind, radius ?? 0f, threshold ?? 0f, itemId);
        }

        /// <summary>
        /// The longest authorable window: an hour of consecutive ticks. Far
        /// beyond any mission, and far below the arithmetic cliff — without a
        /// ceiling, a large-enough sustainSeconds overflows the int cast into
        /// a NEGATIVE window, which fires on the first satisfied tick. The
        /// most patient number an author could type becoming the twitchiest
        /// trigger in the game is exactly the kind of surprise a loader
        /// exists to refuse.
        /// </summary>
        const double MaxWindowMs = 3_600_000;

        /// <summary>
        /// GDD 8.2's fair-under-latency as load-time arithmetic:
        /// ceil(max(sustain, latencyTolerance) / tick). Computed once here so
        /// the runtime counts integer ticks and no float division ever runs
        /// per evaluation. The floor is two ticks, enforced literally: the
        /// runtime counter fires when it REACHES the window, so a window of
        /// one is behaviourally the zero this guard's whole rationale
        /// refuses — a single-tick spike must never resolve a condition.
        /// </summary>
        static int ComputeWindowTicks(float sustainSeconds, int latencyToleranceMs, string ownerLabel)
        {
            if (latencyToleranceMs < 0)
                throw new ArgumentException(
                    $"{ownerLabel} has negative latencyToleranceMs");

            double ms = Math.Max(sustainSeconds * 1000.0, latencyToleranceMs);
            if (ms <= 0.0)
                throw new ArgumentException(
                    $"{ownerLabel} has neither sustainSeconds nor latencyToleranceMs — " +
                    "a single-tick spike must never resolve a condition");

            if (ms > MaxWindowMs)
                throw new ArgumentException(
                    $"{ownerLabel} authors a window over an hour — no mission is that long");

            // The epsilon absorbs binary-fraction noise (0.1s is not exact in a
            // float) so an authored 3.0s window is 90 ticks, never 91.
            int ticks = (int)Math.Ceiling(ms * SimConfig.TickHz / 1000.0 - 1e-6);
            if (ticks < 2)
                throw new ArgumentException(
                    $"{ownerLabel} window is under two ticks — " +
                    "a single-tick spike must never resolve a condition");

            return ticks;
        }

        /// <summary>
        /// Read as a double and refused when fractional: Newtonsoft's int
        /// conversion would quietly round 1000.5, and a loader that rounds is
        /// a loader whose refusals can be dodged by a decimal point.
        /// </summary>
        static int ParseNonNegativeMs(JToken token, string ownerLabel, string field)
        {
            if (token == null) return 0;

            double value = token.Value<double>();
            int rounded = (int)Math.Round(value);
            if (Math.Abs(value - rounded) > 1e-9)
                throw new ArgumentException(
                    $"{ownerLabel} {field} '{value}' is not an integer");
            if (rounded < 0)
                throw new ArgumentException($"{ownerLabel} has negative {field}");
            return rounded;
        }

        static int ParsePressureDelta(JToken token, string triggerId)
        {
            if (token == null) return 0;

            double value = token.Value<double>();
            int rounded = (int)Math.Round(value);
            if (Math.Abs(value - rounded) > 1e-9)
                throw new ArgumentException(
                    $"trigger '{triggerId}' pressureDelta '{value}' is not an integer");
            return rounded;
        }

        /// <summary>
        /// Movement refusal and the bank trigger must agree, so one number
        /// authors both: the path-blocked-by-gradient threshold. Two such
        /// triggers with different thresholds would be two different walls,
        /// and the loader refuses to guess which one movement obeys. No such
        /// trigger means nothing fences this anomaly — the sentinel keeps
        /// every heat sample below the bar.
        /// </summary>
        static float DeriveGradientBlock(List<AnomalyTriggerDef> triggers, string anomalyId)
        {
            float? threshold = null;
            foreach (var trigger in triggers)
            {
                if (trigger.When.Kind != SenseKind.PathBlockedByGradient) continue;
                if (threshold.HasValue && threshold.Value != trigger.When.ThresholdCelsius)
                    throw new ArgumentException(
                        $"anomaly '{anomalyId}' has path-blocked-by-gradient triggers with " +
                        "conflicting thresholds — one number must author both the fence and the bank");
                threshold = trigger.When.ThresholdCelsius;
            }

            return threshold ?? float.MaxValue;
        }

        /// <summary>
        /// The explicit map from authored spelling to compiled sense. This
        /// switch IS the closed vocabulary — extending it means writing the
        /// sense's physics and tests, which is exactly the cost the condition
        /// model puts on new operators.
        /// </summary>
        static SenseKind ParseSense(string sense, string triggerId) => sense switch
        {
            "heat-within" => SenseKind.HeatWithin,
            "strongest-heat-within" => SenseKind.StrongestHeatWithin,
            "path-blocked-by-gradient" => SenseKind.PathBlockedByGradient,
            "gradient-below" => SenseKind.GradientBelow,
            "enclosed-by" => SenseKind.EnclosedBy,
            _ => throw new ArgumentException(
                $"trigger '{triggerId}' has unknown sense '{sense ?? "(missing)"}'"),
        };
    }
}
