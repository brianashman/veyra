using System;
using AppId = Veyra.Core.Primitives.ApplicationId;
using AwesomeAssertions;
using Veyra.Core.Primitives;
using Veyra.Tests.TestInfrastructure;
using Xunit;

namespace Veyra.Tests.Veyra.Core;

[Trait(TestTraits.Category, TestTraits.Categories.Unit)]
[Trait(TestTraits.Speed, TestTraits.Speeds.Fast)]
public sealed class EntityIdTests
{
    [Fact]
    public void EntityIds_Format_Match_DomainModel_Specification()
    {
        new SiteId(3).ToString().Should().Be("site-0003");
        new DepartmentId(12).ToString().Should().Be("dept-0012");
        new PersonId(42).ToString().Should().Be("person-000042");
        new DirectoryId(1).ToString().Should().Be("dir-0001");
        new AccountId(137).ToString().Should().Be("acct-000137");
        new GroupId(210).ToString().Should().Be("grp-000210");
        new HostId(318).ToString().Should().Be("host-000318");
        new NetworkSegmentId(4).ToString().Should().Be("seg-0004");
        new SubnetId(11).ToString().Should().Be("net-0011");
        new ServiceId(21).ToString().Should().Be("svc-0021");
        new AppId(7).ToString().Should().Be("app-0007");
        new TenantId(2).ToString().Should().Be("ten-0002");
        new ShareId(5).ToString().Should().Be("share-0005");
        new DocumentId(12345).ToString().Should().Be("doc-0012345");
        new MailboxId(42).ToString().Should().Be("mbx-000042");
        new SensorId(31).ToString().Should().Be("sensor-00031");
        new SinkId(57).ToString().Should().Be("sink-00057");
        new ExternalPartyId(9).ToString().Should().Be("ext-0009");
        new WorldChangeId(1234).ToString().Should().Be("chg-00001234");
    }

    [Fact]
    public void EntityIds_Parse_RoundTrip_All_Types()
    {
        SiteId.Parse(new SiteId(3).ToString()).Should().Be(new SiteId(3));
        DepartmentId.Parse(new DepartmentId(12).ToString()).Should().Be(new DepartmentId(12));
        PersonId.Parse(new PersonId(42).ToString()).Should().Be(new PersonId(42));
        DirectoryId.Parse(new DirectoryId(1).ToString()).Should().Be(new DirectoryId(1));
        AccountId.Parse(new AccountId(137).ToString()).Should().Be(new AccountId(137));
        GroupId.Parse(new GroupId(210).ToString()).Should().Be(new GroupId(210));
        HostId.Parse(new HostId(318).ToString()).Should().Be(new HostId(318));
        NetworkSegmentId.Parse(new NetworkSegmentId(4).ToString()).Should().Be(new NetworkSegmentId(4));
        SubnetId.Parse(new SubnetId(11).ToString()).Should().Be(new SubnetId(11));
        ServiceId.Parse(new ServiceId(21).ToString()).Should().Be(new ServiceId(21));
        AppId.Parse(new AppId(7).ToString()).Should().Be(new AppId(7));
        TenantId.Parse(new TenantId(2).ToString()).Should().Be(new TenantId(2));
        ShareId.Parse(new ShareId(5).ToString()).Should().Be(new ShareId(5));
        DocumentId.Parse(new DocumentId(12345).ToString()).Should().Be(new DocumentId(12345));
        MailboxId.Parse(new MailboxId(42).ToString()).Should().Be(new MailboxId(42));
        SensorId.Parse(new SensorId(31).ToString()).Should().Be(new SensorId(31));
        SinkId.Parse(new SinkId(57).ToString()).Should().Be(new SinkId(57));
        ExternalPartyId.Parse(new ExternalPartyId(9).ToString()).Should().Be(new ExternalPartyId(9));
        WorldChangeId.Parse(new WorldChangeId(1234).ToString()).Should().Be(new WorldChangeId(1234));
    }

    [Fact]
    public void RunIds_Format_And_Parse_RoundTrip()
    {
        ActivityId act = new(0x00000001a2f3UL);
        ActionId acn = new(0x0000004c19beUL);
        ObservationId obs = new(0x0000009a7d10UL);

        act.ToString().Should().Be("act-00000001a2f3");
        acn.ToString().Should().Be("acn-0000004c19be");
        obs.ToString().Should().Be("obs-0000009a7d10");

        ActivityId.Parse(act.ToString()).Should().Be(act);
        ActionId.Parse(acn.ToString()).Should().Be(acn);
        ObservationId.Parse(obs.ToString()).Should().Be(obs);
    }

    [Fact]
    public void RecordId_Packs_24Bit_Sink_And_40Bit_Sequence()
    {
        SinkId sink = new(0x000039u);
        long seq = 0x00000a41f2L;

        var id = RecordId.Create(sink, seq);
        id.Sink.Should().Be(sink);
        id.Sequence.Should().Be(seq);
        id.ToString().Should().Be("r-000039-00000a41f2");
        RecordId.Parse("r-000039-00000a41f2").Should().Be(id);

        var maxId = RecordId.Create(new SinkId(RecordId.MaxSinkValue), RecordId.MaxSequenceValue);
        maxId.Sink.Value.Should().Be(RecordId.MaxSinkValue);
        maxId.Sequence.Should().Be(RecordId.MaxSequenceValue);
        maxId.ToString().Should().Be("r-ffffff-ffffffffff");
        RecordId.Parse(maxId.ToString()).Should().Be(maxId);
    }

    [Fact]
    public void RecordId_Rejects_Overflowing_Components()
    {
        Action badSink = () => RecordId.Create(new SinkId(RecordId.MaxSinkValue + 1u), 0);
        Action badSeqNeg = () => RecordId.Create(new SinkId(1), -1);
        Action badSeqMax = () => RecordId.Create(new SinkId(1), RecordId.MaxSequenceValue + 1L);

        badSink.Should().Throw<ArgumentOutOfRangeException>();
        badSeqNeg.Should().Throw<ArgumentOutOfRangeException>();
        badSeqMax.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void EntityId_Invalid_Parse_Returns_False()
    {
        HostId.TryParse("person-000001", out _).Should().BeFalse();
        HostId.TryParse("host-", out _).Should().BeFalse();
        HostId.TryParse("host-+1", out _).Should().BeFalse();
        HostId.TryParse("host-12a", out _).Should().BeFalse();
        RecordId.TryParse("r-000039-000a41f2", out _).Should().BeFalse();
        ActivityId.TryParse("act-123", out _).Should().BeFalse();
    }
}
