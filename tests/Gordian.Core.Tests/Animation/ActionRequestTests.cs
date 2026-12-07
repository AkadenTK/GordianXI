// tests/Gordian.Core.Tests/Animation/ActionRequestTests.cs
using System.Diagnostics;
using Gordian.Core.Animation;
using Xunit;

namespace Gordian.Core.Tests.Animation
{
    /// <summary>Which targets an action still has a hit to land on (#777: a body kept under InvisFlag waits for it).</summary>
    public class ActionRequestTests
    {
        [Fact]
        public void HasHitPendingOn_CountsOnlyTheTargetsNotYetShown()
        {
            var request = new ActionRequest { ActorId = 1, Hits = new[] { new ActionHit(2, default), new ActionHit(3, default) } };
            Assert.True(request.HasHitPendingOn(2));
            Assert.True(request.HasHitPendingOn(3));
            Assert.False(request.HasHitPendingOn(4));

            // One target every 30 ticks (#773): the first call shows the first target's result only.
            request.MarkStarted(Stopwatch.GetTimestamp(), hitTick: 10, hitTargetStepTicks: 30);
            long first = Stopwatch.GetTimestamp();
            request.DeliverHits(first);
            Assert.False(request.HasHitPendingOn(2));
            Assert.True(request.HasHitPendingOn(3));

            request.DeliverHits(first + Stopwatch.Frequency);
            Assert.False(request.HasHitPendingOn(3));
        }
    }
}
