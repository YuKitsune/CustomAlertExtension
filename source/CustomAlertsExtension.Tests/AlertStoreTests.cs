using CustomAlertsExtension.Core;
using Shouldly;

namespace CustomAlertsExtension.Tests;

public class AlertStoreTests
{
    static AlertRecord Alert(
        string id,
        AlertPriority priority = AlertPriority.P2,
        string owner = "dev.example.plugin",
        string callsign = "QFA1",
        string text = "TEST") =>
        new()
        {
            Key = new AlertKey(owner, id),
            Text = text,
            Priority = priority,
            Callsign = callsign,
        };

    [Fact]
    public void Activate_AddsTheAlert_AndRaisesActivated()
    {
        var store = new AlertStore();
        var changes = new List<AlertChange>();
        store.Changed += (_, e) => changes.AddRange(e.Changes);

        store.Activate(Alert("a"));

        store.Alerts.Single().Key.ShouldBe(new AlertKey("dev.example.plugin", "a"));
        changes.Single().Kind.ShouldBe(AlertChangeKind.Activated);
    }

    [Fact]
    public void Activate_TheSameContent_DoesNothing()
    {
        var store = new AlertStore();
        store.Activate(Alert("a"));
        var changes = new List<AlertChange>();
        store.Changed += (_, e) => changes.AddRange(e.Changes);

        store.Activate(Alert("a"));

        changes.ShouldBeEmpty();
    }

    [Fact]
    public void Activate_AnActiveAlert_ChangesItsContent_AndKeepsItsState()
    {
        var store = new AlertStore();
        store.Activate(Alert("a", AlertPriority.P3));
        var key = store.Alerts.Single().Key;
        store.SetState(key, inhibited: true, cancelled: false);
        var changes = new List<AlertChange>();
        store.Changed += (_, e) => changes.AddRange(e.Changes);

        store.Activate(Alert("a", AlertPriority.P1, text: "NEW"));

        var alert = store.Find(key)!;
        alert.Priority.ShouldBe(AlertPriority.P1);
        alert.Text.ShouldBe("NEW");
        alert.Inhibited.ShouldBeTrue();
        changes.Single().Kind.ShouldBe(AlertChangeKind.Updated);
    }

    [Fact]
    public void Activate_ANewAlert_KeepsItsState()
    {
        // The alerts that vatSys had before the extension started can be inhibited
        var store = new AlertStore();

        store.Activate(Alert("a") with { Inhibited = true });

        store.Alerts.Single().Inhibited.ShouldBeTrue();
    }

    [Fact]
    public void Owners_HaveTheirOwnIds()
    {
        var store = new AlertStore();

        store.Activate(Alert("a", owner: "one"));
        store.Activate(Alert("a", owner: "two"));

        store.Alerts.Count.ShouldBe(2);
    }

    [Fact]
    public void SetState_RaisesStateChanged_OnlyWhenTheStateChanges()
    {
        var store = new AlertStore();
        store.Activate(Alert("a"));
        var key = store.Alerts.Single().Key;
        var changes = new List<AlertChange>();
        store.Changed += (_, e) => changes.AddRange(e.Changes);

        store.SetState(key, inhibited: true, cancelled: false).ShouldBeTrue();
        store.SetState(key, inhibited: true, cancelled: false).ShouldBeFalse();
        store.SetState(new AlertKey("other", "a"), inhibited: true, cancelled: false).ShouldBeFalse();

        changes.Single().Kind.ShouldBe(AlertChangeKind.StateChanged);
        changes.Single().Alert.Inhibited.ShouldBeTrue();
    }

    [Fact]
    public void Deactivate_RemovesTheAlert()
    {
        var store = new AlertStore();
        store.Activate(Alert("a"));
        var changes = new List<AlertChange>();
        store.Changed += (_, e) => changes.AddRange(e.Changes);

        store.Deactivate(new AlertKey("dev.example.plugin", "a")).ShouldBeTrue();
        store.Deactivate(new AlertKey("dev.example.plugin", "a")).ShouldBeFalse();

        store.Alerts.ShouldBeEmpty();
        changes.Single().Kind.ShouldBe(AlertChangeKind.Deactivated);
    }

    [Fact]
    public void Deactivate_ManyAlerts_RaisesOneEvent()
    {
        var store = new AlertStore();
        store.Activate(Alert("a"));
        store.Activate(Alert("b"));
        var events = 0;
        store.Changed += (_, _) => events++;

        store.Deactivate(store.Alerts.Select(a => a.Key).ToList()).ShouldBe(2);

        events.ShouldBe(1);
    }

    [Fact]
    public void DeactivateAll_RemovesOnlyTheAlertsOfTheOwner()
    {
        var store = new AlertStore();
        store.Activate(Alert("a", owner: "one"));
        store.Activate(Alert("b", owner: "one"));
        store.Activate(Alert("a", owner: "two"));

        store.DeactivateAll("one").ShouldBe(2);

        store.Alerts.Single().Key.ShouldBe(new AlertKey("two", "a"));
    }

    [Fact]
    public void GetAlerts_FindsTheAlertsByCallsign_IgnoringCase()
    {
        var store = new AlertStore();
        store.Activate(Alert("a", callsign: "VOZ2"));
        store.Activate(Alert("b", callsign: "JST3"));

        store.GetAlerts("voz2").Single().Key.Id.ShouldBe("a");
        store.GetAlerts("XYZ").ShouldBeEmpty();
        store.GetAlerts(callsign: null).ShouldBeEmpty();
        store.GetAlerts("").ShouldBeEmpty();
    }

    [Fact]
    public void GetAlerts_FindsTheAlertsOfAllTheOwners()
    {
        var store = new AlertStore();
        store.Activate(Alert("STCA-1-QFA1", owner: AlertOwners.VatSys));
        store.Activate(Alert("plugin"));

        store.GetAlerts("QFA1").Select(a => a.Key.Id).ShouldBe(["STCA-1-QFA1", "plugin"], ignoreOrder: true);
    }

    [Fact]
    public void Activate_WithANewCallsign_ChangesTheAircraft()
    {
        var store = new AlertStore();
        store.Activate(Alert("a", callsign: "QFA1"));

        store.Activate(Alert("a", callsign: "VOZ2"));

        store.GetAlerts("QFA1").ShouldBeEmpty();
        store.GetAlerts("VOZ2").Single().Key.Id.ShouldBe("a");
    }

    [Fact]
    public void GetAlerts_IsInTheSequenceOfVatSys()
    {
        // Not inhibited first, then by priority, then by the sequence of activation
        var store = new AlertStore();
        store.Activate(Alert("p3-first", AlertPriority.P3));
        store.Activate(Alert("p1-inhibited", AlertPriority.P1));
        store.Activate(Alert("p2", AlertPriority.P2));
        store.Activate(Alert("p3-second", AlertPriority.P3));
        store.SetState(new AlertKey("dev.example.plugin", "p1-inhibited"), inhibited: true, cancelled: false);

        store.GetAlerts("QFA1").Select(a => a.Key.Id)
            .ShouldBe(["p2", "p3-first", "p3-second", "p1-inhibited"]);
    }

    [Fact]
    public void GetAuralPriority_IsTheMostUrgentAudibleAlert()
    {
        var store = new AlertStore();
        store.Activate(Alert("p3", AlertPriority.P3));
        store.Activate(Alert("p1-not-audible", AlertPriority.P1, callsign: "OTHER"));
        store.Activate(Alert("p2", AlertPriority.P2));

        store.GetAuralPriority(a => a.Callsign == "QFA1").ShouldBe(AlertPriority.P2);
    }

    [Fact]
    public void GetAuralPriority_IgnoresInhibitedAndCancelledAlerts()
    {
        var store = new AlertStore();
        store.Activate(Alert("p1", AlertPriority.P1));
        store.Activate(Alert("p2", AlertPriority.P2));
        store.Activate(Alert("p4", AlertPriority.P4));
        store.SetState(new AlertKey("dev.example.plugin", "p1"), inhibited: true, cancelled: false);
        store.SetState(new AlertKey("dev.example.plugin", "p2"), inhibited: true, cancelled: true);

        store.GetAuralPriority(_ => true).ShouldBe(AlertPriority.P4);
    }

    [Fact]
    public void GetAuralPriority_IsNull_WhenNoAlertIsAudible()
    {
        var store = new AlertStore();
        store.Activate(Alert("a"));

        store.GetAuralPriority(_ => false).ShouldBeNull();
        new AlertStore().GetAuralPriority(_ => true).ShouldBeNull();
    }

    [Fact]
    public async Task ChangesFromManyThreads_AreAllApplied()
    {
        var store = new AlertStore();

        await Task.WhenAll(Enumerable.Range(0, 500).Select(i => Task.Run(() =>
        {
            store.Activate(Alert($"a{i}"));
            if (i % 2 == 0)
                store.Deactivate(new AlertKey("dev.example.plugin", $"a{i}"));
        })));

        store.Alerts.Count.ShouldBe(250);
        store.Alerts.Select(a => a.Sequence).ShouldBeInOrder();
    }
}
