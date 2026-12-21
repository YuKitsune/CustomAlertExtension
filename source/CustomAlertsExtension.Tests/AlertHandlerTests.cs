using CustomAlertsExtension.Core;
using CustomAlertsExtension.Core.Contracts;
using CustomAlertsExtension.Core.Handlers;
using Shouldly;

namespace CustomAlertsExtension.Tests;

public class AlertHandlerTests
{
    const string Sender = "dev.example.plugin";

    static ActivateAlertMessage Message(string id = "a") => new()
    {
        Id = id,
        Callsign = "QFA1",
        Text = "TEST",
        Priority = AlertPriority.P2,
    };

    static Task Activate(AlertStore store, ActivateAlertMessage message, string sender = Sender) =>
        new ActivateAlertHandler(store).Handle(new ActivateAlertCommand(sender, message), CancellationToken.None);

    [Fact]
    public async Task Activate_AddsTheAlert_WithTheSenderAsTheOwner()
    {
        var store = new AlertStore();

        await Activate(store, Message() with
        {
            Callsign = " QFA1 ",
            Text = " TEST ",
            Style = AlertStyle.Emergency,
            CanCancel = true,
        });

        var alert = store.Alerts.Single();
        alert.Key.ShouldBe(new AlertKey(Sender, "a"));
        alert.Callsign.ShouldBe("QFA1");
        alert.Text.ShouldBe("TEST");
        alert.Priority.ShouldBe(AlertPriority.P2);
        alert.Style.ShouldBe(AlertStyle.Emergency);
        alert.CanCancel.ShouldBeTrue();
    }

    public static TheoryData<string, ActivateAlertMessage> InvalidMessages => new()
    {
        { "no ID", Message() with { Id = " " } },
        { "no callsign", Message() with { Callsign = "" } },
        { "blank callsign", Message() with { Callsign = " " } },
        { "null callsign", Message() with { Callsign = null! } },
        { "no text", Message() with { Text = "" } },
        { "no priority", Message() with { Priority = 0 } },
        { "unknown priority", Message() with { Priority = (AlertPriority)5 } },
        { "unknown style", Message() with { Style = (AlertStyle)7 } },
    };

    [Theory]
    [MemberData(nameof(InvalidMessages))]
    public async Task Activate_RejectsAnInvalidMessage(string reason, ActivateAlertMessage message)
    {
        var store = new AlertStore();

        await Should.ThrowAsync<InvalidAlertMessageException>(() => Activate(store, message), reason);

        store.Alerts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData(AlertOwners.VatSys)]
    [InlineData("VATSYS")]
    public async Task Activate_RejectsASenderThatIsNotAPlugin(string sender)
    {
        var store = new AlertStore();

        await Should.ThrowAsync<InvalidAlertMessageException>(() => Activate(store, Message(), sender));

        store.Alerts.ShouldBeEmpty();
    }

    [Fact]
    public async Task Deactivate_RemovesOnlyTheAlertOfTheSender()
    {
        var store = new AlertStore();
        await Activate(store, Message());
        await Activate(store, Message(), sender: "dev.example.other");

        await new DeactivateAlertHandler(store).Handle(
            new DeactivateAlertCommand(Sender, new DeactivateAlertMessage { Id = "a" }),
            CancellationToken.None);

        store.Alerts.Single().Key.Owner.ShouldBe("dev.example.other");
    }

    [Fact]
    public async Task Deactivate_AnAlertThatIsNotActive_IsNotAnError()
    {
        var store = new AlertStore();

        await new DeactivateAlertHandler(store).Handle(
            new DeactivateAlertCommand(Sender, new DeactivateAlertMessage { Id = "missing" }),
            CancellationToken.None);
    }

    [Fact]
    public async Task Deactivate_CannotRemoveTheAlertsOfVatSys()
    {
        var store = new AlertStore();
        store.Activate(new AlertRecord
        {
            Key = new AlertKey(AlertOwners.VatSys, "STCA-1"),
            Callsign = "QFA1",
            Text = "STCA",
            Priority = AlertPriority.P1,
        });

        await Should.ThrowAsync<InvalidAlertMessageException>(() => new DeactivateAllAlertsHandler(store).Handle(
            new DeactivateAllAlertsCommand(AlertOwners.VatSys),
            CancellationToken.None));

        store.Alerts.Count.ShouldBe(1);
    }

    [Fact]
    public async Task DeactivateAll_RemovesAllTheAlertsOfTheSender()
    {
        var store = new AlertStore();
        await Activate(store, Message("a"));
        await Activate(store, Message("b"));
        await Activate(store, Message("a"), sender: "dev.example.other");

        await new DeactivateAllAlertsHandler(store).Handle(new DeactivateAllAlertsCommand(Sender), CancellationToken.None);

        store.Alerts.Single().Key.Owner.ShouldBe("dev.example.other");
    }
}
