using System.Collections;
using ContainmentDetail.Core.Sim;
using Unity.Multiplayer.Tools.NetworkSimulator.Runtime;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace ContainmentDetail.Runtime.Net
{
    /// <summary>
    /// Drives one peer of a two-process networking test from the command line.
    ///
    /// This exists because neither existing test layer covers a real socket.
    /// Host mode is one process at zero RTT, so prediction has nothing to
    /// correct; the latency harness is a model of a network, not a network.
    /// Two of these, in two processes, is the first thing that exercises the
    /// actual transport.
    ///
    ///   ContainmentDetail.exe -mode server -port 7777 -seconds 20
    ///   ContainmentDetail.exe -mode client -port 7777 -seconds 20 -latency 120 -jitter 30 -loss 5
    ///
    /// Everything it learns goes to stdout prefixed [peer], because asserting
    /// from outside the process is the only option available.
    /// </summary>
    public sealed class HeadlessPeer : MonoBehaviour
    {
        NetworkManager _manager;
        NetworkedWorldHost _host;

        string _mode = "server";
        ushort _port = 7777;
        float _seconds = 20f;
        int _latencyMs;
        int _jitterMs;
        int _lossPercent;

        /// <summary>Peaks sampled while the player is actually moving.</summary>
        float _peakCorrection;
        float _peakLead;
        int _peakPending;

        void Start()
        {
            ParseArguments();

            _manager = FindAnyObjectByType<NetworkManager>();
            _host = FindAnyObjectByType<NetworkedWorldHost>();

            if (_manager == null || _host == null)
            {
                Log($"FATAL missing NetworkManager={_manager == null} host={_host == null}");
                Quit(2);
                return;
            }

            var transport = _manager.GetComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1", _port);

            // Conditioning comes from com.unity.multiplayer.tools, not from
            // UnityTransport.SetDebugSimulatorParameters — that one is obsolete
            // in NGO 2.x and, by its own deprecation message, "has no effect".
            //
            // IsAvailable is logged rather than assumed. The whole reason this
            // path exists is that the previous API silently did nothing, and a
            // simulator that is present but inactive would reproduce exactly
            // that failure with a different name.
            if (_latencyMs > 0 || _jitterMs > 0 || _lossPercent > 0)
            {
                var simulator = _manager.GetComponent<NetworkSimulator>();
                if (simulator == null)
                {
                    Log("WARN no NetworkSimulator component; this run is unconditioned");
                }
                else
                {
                    simulator.ConnectionPreset = NetworkSimulatorPreset.Create(
                        "harness",
                        "two-peer latency run",
                        _latencyMs,
                        _jitterMs,
                        0,
                        _lossPercent);

                    Log($"simulator delay={_latencyMs}ms jitter={_jitterMs}ms " +
                        $"loss={_lossPercent}% available={simulator.IsAvailable}");
                }
            }

            bool started = _mode == "server" ? _manager.StartServer() : _manager.StartClient();
            Log($"mode={_mode} port={_port} started={started}");

            if (!started) { Quit(3); return; }

            StartCoroutine(Run());
        }

        IEnumerator Run()
        {
            // Give the connection a moment before anyone judges it.
            yield return new WaitForSeconds(2f);
            Log($"connected={_manager.IsConnectedClient || _manager.IsServer} " +
                $"clients={(_manager.IsServer ? _manager.ConnectedClientsIds.Count : -1)}");

            if (_mode == "client")
            {
                // Walk until actually near crate-1 at (3, 0, 2), not for a fixed
                // duration. A timed walk overshoots — 6s at 4.2m/s is 25m against
                // a 3.6m target, which parks the player in a corner clamped on
                // both axes and never tests the grab at all.
                var target = new Vector2(3f, 2f);
                float yaw = Mathf.Atan2(target.x, target.y);
                _host.Yaw = yaw;
                _host.MoveIntent = new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));

                // Sampled while moving, not at the end. A settled player has
                // nothing left to correct, so reporting only the final value
                // measures convergence and calls it prediction — which is how
                // an inert predictor would look identical to a working one.
                float walkDeadline = Time.realtimeSinceStartup + 10f;
                while (Time.realtimeSinceStartup < walkDeadline)
                {
                    var p = _host.Prediction.Predicted;
                    var c = _host.Prediction.Confirmed;

                    _peakCorrection = Mathf.Max(_peakCorrection, _host.Prediction.LastCorrection);
                    _peakLead = Mathf.Max(_peakLead, Movement.DistanceXZ(p, c));
                    _peakPending = Mathf.Max(_peakPending, _host.Prediction.PendingCount);

                    if (Vector2.Distance(new Vector2(p.X, p.Z), target) <= 1f) break;
                    yield return null;
                }

                _host.MoveIntent = Vector2.zero;
                var stopped = _host.Prediction.Predicted;
                Log($"arrived at {stopped.X:F2},{stopped.Z:F2} " +
                    $"({Vector2.Distance(new Vector2(stopped.X, stopped.Z), target):F2}m from crate-1)");

                yield return new WaitForSeconds(1.5f);
                _host.RequestInteract();
                yield return new WaitForSeconds(1.5f);

                // The Milestone 1 stamp: deploy a sensor over the real socket,
                // hold still through its arming window, move inside its radius,
                // stop — and expect the episode back through snapshots.
                _host.RequestDeploy("motion-sensor");
                yield return new WaitForSeconds(2.5f);
                Log($"sensor deployed; observations so far={_host.Observations.Count} (should be 0 - arming)");

                _host.MoveIntent = new Vector2(0f, 1f);
                yield return new WaitForSeconds(0.7f);
                _host.MoveIntent = Vector2.zero;
                yield return new WaitForSeconds(1.5f);
            }

            float deadline = Time.realtimeSinceStartup + _seconds;
            while (Time.realtimeSinceStartup < deadline) yield return new WaitForSeconds(0.5f);

            Report();
            yield return new WaitForSeconds(0.5f);
            Quit(0);
        }

        void Report()
        {
            if (_mode == "server")
            {
                var world = _host.ServerWorld;
                if (world == null) { Log("RESULT server has no world"); return; }

                var snapshot = world.Snapshot();
                Log($"RESULT tick={world.Tick} players={snapshot.Players.Count}");

                foreach (var player in snapshot.Players)
                    Log($"RESULT player id={player.Id} " +
                        $"pos={player.Position.X:F3},{player.Position.Z:F3} " +
                        $"carrying={player.Carrying ?? "none"}");

                foreach (var crate in snapshot.Crates)
                    Log($"RESULT crate id={crate.Id} held={(crate.HeldBy ?? "none")}");

                Log($"RESULT evidence={world.Evidence.Count}");
                return;
            }

            var prediction = _host.Prediction;
            if (prediction == null) { Log("RESULT client has no prediction"); return; }

            // Reported so a run can never be mistaken for conditioned when it
            // was not. An inactive simulator is the exact failure that made the
            // previous approach worthless.
            var sim = _manager.GetComponent<NetworkSimulator>();
            Log($"RESULT simulatorActive={(sim != null && sim.IsAvailable)} " +
                $"preset={(sim?.ConnectionPreset?.PacketDelayMs.ToString() ?? "none")}ms");

            Log($"RESULT connected={_manager.IsConnectedClient} " +
                $"lastTick={_host.LastAppliedTick} inputs={_host.LocalInputSeq}");
            Log($"RESULT predicted={prediction.Predicted.X:F3},{prediction.Predicted.Z:F3} " +
                $"confirmed={prediction.Confirmed.X:F3},{prediction.Confirmed.Z:F3}");

            float drift = Movement.DistanceXZ(prediction.Predicted, prediction.Confirmed);
            Log($"RESULT settled pending={prediction.PendingCount} " +
                $"lastCorrection={prediction.LastCorrection:F4} driftFromConfirmed={drift:F4}");

            // The numbers that actually say whether prediction did anything.
            // peakLead is how far ahead of the server's last word the player was
            // drawn while moving — with no prediction it would be zero, and it
            // should scale with speed times round-trip time.
            Log($"RESULT observations={_host.Observations.Count}");
            foreach (var observation in _host.Observations)
                Log($"RESULT observation seq={observation.Seq} kind={observation.Kind} " +
                    $"source={observation.SourceId} channel={observation.ChannelId} " +
                    $"duration={observation.DurationTicks}");

            Log($"RESULT moving peakLead={_peakLead:F3}m " +
                $"peakCorrection={_peakCorrection:F4}m peakPending={_peakPending}");
        }

        void ParseArguments()
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                switch (args[i])
                {
                    case "-mode": _mode = args[i + 1]; break;
                    case "-port": ushort.TryParse(args[i + 1], out _port); break;
                    case "-seconds": float.TryParse(args[i + 1], out _seconds); break;
                    case "-latency": int.TryParse(args[i + 1], out _latencyMs); break;
                    case "-jitter": int.TryParse(args[i + 1], out _jitterMs); break;
                    case "-loss": int.TryParse(args[i + 1], out _lossPercent); break;
                }
            }
        }

        static void Log(string message) => Debug.Log($"[peer] {message}");

        void Quit(int code)
        {
            if (_manager != null && _manager.IsListening) _manager.Shutdown();
            Application.Quit(code);
        }
    }
}
