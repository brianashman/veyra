using System;
using System.Collections.Generic;
using AwesomeAssertions;
using Veyra.Core.Primitives;
using Veyra.Core.Simulation;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Core.Simulation;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class SchedulerAndSinkBufferTests
{
    private static readonly SimInstant _t0 = SimInstant.FromUtc(2026, 3, 2, 8, 0, 0);

    [Fact]
    public void Scheduler_Orders_By_Time_Then_Scheduling_Sequence()
    {
        var scheduler = new Scheduler<string>();
        scheduler.Schedule(_t0.Add(TimeSpan.FromSeconds(5)), "late");
        scheduler.Schedule(_t0, "first-at-t0");
        scheduler.Schedule(_t0, "second-at-t0");

        var order = new List<string>();
        while (scheduler.TryDequeue(out _, out string item))
        {
            order.Add(item);
        }

        order.Should().Equal("first-at-t0", "second-at-t0", "late");
    }

    [Fact]
    public void Scheduler_Rejects_Scheduling_Into_The_Past()
    {
        var scheduler = new Scheduler<int>();
        scheduler.Schedule(_t0.Add(TimeSpan.FromMinutes(1)), 1);
        scheduler.TryDequeue(out _, out _).Should().BeTrue();

        Action act = () => scheduler.Schedule(_t0, 2);
        act.Should().Throw<InvalidOperationException>();
        scheduler.Schedule(_t0.Add(TimeSpan.FromMinutes(1)), 3).Sequence.Should().Be(1);
    }

    [Fact]
    public void SinkBuffer_Releases_In_WriteTime_Order_With_Consecutive_Sequences()
    {
        var sink = new SinkBuffer<string>(new SinkId(3), initialSequence: 1_000_000);
        sink.Write(_t0.Add(TimeSpan.FromSeconds(2)), "b");
        sink.Write(_t0.Add(TimeSpan.FromSeconds(1)), "a");
        sink.Write(_t0.Add(TimeSpan.FromSeconds(2)), "c");
        sink.Write(_t0.Add(TimeSpan.FromSeconds(9)), "z");

        var emitted = new List<SequencedRecord<string>>();
        sink.AdvanceWatermark(_t0.Add(TimeSpan.FromSeconds(2)), emitted.Add);

        emitted.ConvertAll(r => r.Record).Should().Equal("a", "b", "c");
        emitted.ConvertAll(r => r.Id.Sequence).Should().Equal(1_000_000L, 1_000_001L, 1_000_002L);
        emitted[0].Id.Sink.Should().Be(new SinkId(3));
        sink.Pending.Should().Be(1);

        sink.FlushAll(emitted.Add);
        emitted[^1].Record.Should().Be("z");
        emitted[^1].Id.Sequence.Should().Be(1_000_003L);
    }

    [Fact]
    public void SinkBuffer_Rejects_Late_Writes_And_Backwards_Watermarks()
    {
        var sink = new SinkBuffer<int>(new SinkId(0));
        sink.AdvanceWatermark(_t0, _ => { });

        Action late = () => sink.Write(_t0.Subtract(TimeSpan.FromTicks(1)), 1);
        late.Should().Throw<InvalidOperationException>();
        Action back = () => sink.AdvanceWatermark(_t0.Subtract(TimeSpan.FromSeconds(1)), _ => { });
        back.Should().Throw<InvalidOperationException>();
    }
}
