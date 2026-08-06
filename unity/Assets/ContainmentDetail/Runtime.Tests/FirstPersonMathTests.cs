using ContainmentDetail.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace ContainmentDetail.Runtime.Tests
{
    /// <summary>
    /// The change of basis the whole first-person slice hangs on. The
    /// simulation, wire and prediction are untouched by first person — which
    /// is only true if this rotation agrees exactly with the simulation's
    /// idea of forward (Movement.ForwardFromYaw: yaw 0 faces +Z).
    /// </summary>
    [TestFixture]
    public class FirstPersonMathTests
    {
        const float HalfPi = Mathf.PI / 2f;

        [Test]
        public void ForwardAtYawZeroIsWorldNorth()
        {
            var intent = FirstPersonMath.WorldIntent(0f, 1f, 0f);
            Assert.That(intent.x, Is.EqualTo(0f).Within(1e-6f));
            Assert.That(intent.y, Is.EqualTo(1f).Within(1e-6f));
        }

        [Test]
        public void ForwardFacingEastIsWorldEast()
        {
            var intent = FirstPersonMath.WorldIntent(HalfPi, 1f, 0f);
            Assert.That(intent.x, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(intent.y, Is.EqualTo(0f).Within(1e-6f));
        }

        [Test]
        public void StrafeRightAtYawZeroIsWorldEast()
        {
            var intent = FirstPersonMath.WorldIntent(0f, 0f, 1f);
            Assert.That(intent.x, Is.EqualTo(1f).Within(1e-6f));
            Assert.That(intent.y, Is.EqualTo(0f).Within(1e-6f));
        }

        [Test]
        public void StrafeRightFacingEastIsWorldSouth()
        {
            var intent = FirstPersonMath.WorldIntent(HalfPi, 0f, 1f);
            Assert.That(intent.x, Is.EqualTo(0f).Within(1e-6f));
            Assert.That(intent.y, Is.EqualTo(-1f).Within(1e-6f));
        }

        [Test]
        public void BackpedalIsForwardNegated()
        {
            var forward = FirstPersonMath.WorldIntent(0.7f, 1f, 0f);
            var back = FirstPersonMath.WorldIntent(0.7f, -1f, 0f);
            Assert.That(back.x, Is.EqualTo(-forward.x).Within(1e-6f));
            Assert.That(back.y, Is.EqualTo(-forward.y).Within(1e-6f));
        }

        [Test]
        public void TheRotationAgreesWithTheSimulationsForward()
        {
            // The weld: pushing pure-forward at any yaw must be exactly the
            // direction the simulation calls "forward" for that yaw — the
            // direction a carried crate rides and a deployed tripod lands.
            for (float yaw = -3f; yaw <= 3f; yaw += 0.37f)
            {
                var intent = FirstPersonMath.WorldIntent(yaw, 1f, 0f);
                var simForward = ContainmentDetail.Core.Sim.Movement.ForwardFromYaw(yaw);
                Assert.That(intent.x, Is.EqualTo(simForward.X).Within(1e-5f), $"yaw {yaw}");
                Assert.That(intent.y, Is.EqualTo(simForward.Z).Within(1e-5f), $"yaw {yaw}");
            }
        }

        [Test]
        public void ADiagonalGainsNothingAfterTheServerNormalises()
        {
            var intent = FirstPersonMath.WorldIntent(1.1f, 1f, 1f);
            Assert.That(intent.magnitude, Is.EqualTo(Mathf.Sqrt(2f)).Within(1e-5f),
                "magnitude is preserved here; the simulation clamps it to one");
        }
    }
}
