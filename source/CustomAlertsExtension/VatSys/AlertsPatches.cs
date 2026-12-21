using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using vatsys;

namespace CustomAlertsExtension.VatSys;

/// <summary>
/// The Harmony patches that send the methods of <c>vatsys.Alerts</c> to <see cref="AlertsBridge"/>.
/// </summary>
/// <remarks>
/// Each prefix returns false, so that the vatSys method does not run. If the bridge is not available, or the prefix
/// fails, the prefix returns true and the vatSys method runs.
/// The parameters are positional (<c>__0</c>), and <c>vatsys.Alert</c> is <c>object</c> because it is internal.
/// </remarks>
static class AlertsPatches
{
    const int ExpectedLabelTextReplacements = 2;

    public static void Apply(Harmony harmony, VatSysAlertInterop interop)
    {
        var alerts = interop.AlertsType;
        var alert = interop.AlertType;

        Prefix(harmony, alerts, "AddAlert", [alert], nameof(AddAlert));
        Prefix(harmony, alerts, "RemoveAlert", [alert], nameof(RemoveAlert));
        Prefix(harmony, alerts, "RemoveAlerts", [typeof(Track), typeof(AlertTypes)], nameof(RemoveAlertsOfTypes));
        Prefix(harmony, alerts, "RemoveAlerts", [typeof(Track)], nameof(RemoveAlerts));
        Prefix(harmony, alerts, "RemoveRadarAlerts", [typeof(Track)], nameof(RemoveRadarAlerts));
        Prefix(harmony, alerts, "ClearAllAlerts", [], nameof(ClearAllAlerts));
        Prefix(harmony, alerts, "GetAlerts", [typeof(Track)], nameof(GetAlerts));
        Prefix(harmony, alerts, "GetAlerts", [typeof(Track), typeof(AlertTypes)], nameof(GetAlertsOfTypes));
        Prefix(harmony, alerts, "HasAlert", [typeof(Track)], nameof(HasAlert));
        Prefix(harmony, alerts, "HasAlert", [typeof(Track), typeof(AlertTypes)], nameof(HasAlertOfTypes));
        Prefix(harmony, alerts, "HasAlert", [typeof(Track), typeof(Track), typeof(AlertTypes)], nameof(HasPairAlertOfTypes));
        Prefix(harmony, alerts, "UpdateAuralAlerts", [], nameof(UpdateAuralAlerts));
        Prefix(harmony, AccessTools.PropertyGetter(alerts, "AircraftAlerts"), nameof(AircraftAlerts));

        harmony.Patch(
            interop.PaintLabel,
            transpiler: new HarmonyMethod(typeof(AlertsPatches), nameof(PaintLabelTranspiler)));
    }

    static void Prefix(Harmony harmony, Type type, string name, Type[] parameters, string prefix) =>
        Prefix(harmony, AccessTools.Method(type, name, parameters), prefix);

    static void Prefix(Harmony harmony, MethodInfo? original, string prefix)
    {
        if (original is null)
            throw new MissingMemberException($"Cannot find the vatSys method for the patch {prefix}. This version of vatSys is not supported.");

        harmony.Patch(original, prefix: new HarmonyMethod(typeof(AlertsPatches), prefix));
    }

    static bool AddAlert(object __0) =>
        Run(nameof(AddAlert), b => b.AddVatSysAlert(__0));

    static bool RemoveAlert(object __0) =>
        Run(nameof(RemoveAlert), b => b.RemoveVatSysAlerts(s => ReferenceEquals(s, __0)));

    static bool RemoveAlertsOfTypes(Track __0, AlertTypes __1) =>
        Run(nameof(RemoveAlertsOfTypes), b => b.RemoveVatSysAlerts(s => b.HasType(s, __1) && b.IsOnTrack(s, __0)));

    static bool RemoveAlerts(Track __0) =>
        Run(nameof(RemoveAlerts), b => b.RemoveVatSysAlerts(s => b.IsOnTrack(s, __0)));

    static bool RemoveRadarAlerts(Track __0) =>
        Run(nameof(RemoveRadarAlerts), b => b.RemoveVatSysAlerts(s => b.IsOnTrack(s, __0) && b.HasType(s, AlertTypes.Radar)));

    // vatSys calls it when the controller disconnects
    static bool ClearAllAlerts() =>
        Run(nameof(ClearAllAlerts), b => b.RemoveVatSysAlerts(_ => true));

    static bool UpdateAuralAlerts() =>
        Run(nameof(UpdateAuralAlerts), b => b.UpdateTone());

    // The labels and the strips call this for each track, for each frame
    static bool GetAlerts(Track __0, ref object __result) =>
        Run(nameof(GetAlerts), b => b.GetAlerts(__0), ref __result);

    static bool GetAlertsOfTypes(Track __0, AlertTypes __1, ref object __result) =>
        Run(nameof(GetAlertsOfTypes), b => b.GetVatSysAlerts(s => b.HasType(s, __1) && b.IsOnTrack(s, __0)), ref __result);

    static bool HasAlert(Track __0, ref bool __result) =>
        Run(nameof(HasAlert), b => b.GetAlerts(__0).Count > 0, ref __result);

    static bool HasAlertOfTypes(Track __0, AlertTypes __1, ref bool __result) =>
        Run(nameof(HasAlertOfTypes), b => b.GetVatSysAlerts(s => b.HasType(s, __1) && b.IsOnTrack(s, __0)).Count > 0, ref __result);

    static bool HasPairAlertOfTypes(Track __0, Track __1, AlertTypes __2, ref bool __result) =>
        Run(nameof(HasPairAlertOfTypes), b => b.GetVatSysAlerts(s => b.HasType(s, __2) && b.IsOnTracks(s, __0, __1)).Count > 0, ref __result);

    static bool AircraftAlerts(ref object __result) =>
        Run(nameof(AircraftAlerts), b => b.GetAllAlerts(), ref __result);

    /// <summary>
    /// Shows the text of the alert in the warning and the emergency label items.
    /// </summary>
    /// <remarks>
    /// vatSys draws <c>alert.Type.ToString()</c>. The compiler makes this IL for it:
    /// <code>
    /// callvirt   AlertTypes Alert::get_Type()
    /// stloc.s    tmp
    /// ldloca.s   tmp
    /// constrained. AlertTypes
    /// callvirt   string Object::ToString()
    /// </code>
    /// The transpiler changes the first instruction to <c>call LabelText(alert)</c>, and the next four to <c>nop</c>.
    /// The other uses of <c>Alert.Type</c> in the method (the colour of the border) do not change.
    /// </remarks>
    static IEnumerable<CodeInstruction> PaintLabelTranspiler(IEnumerable<CodeInstruction> instructions)
    {
        var interop = AlertsBridge.Current?.Interop
            ?? throw new InvalidOperationException("The alerts bridge is not available.");

        var getType = interop.AlertTypeGetter;
        var toString = AccessTools.Method(typeof(object), nameof(ToString));
        var labelText = AccessTools.Method(typeof(AlertsPatches), nameof(LabelText));

        var code = instructions.ToList();
        var replacements = 0;
        for (var i = 0; i + 4 < code.Count; i++)
        {
            if (!code[i].Calls(getType)
                || !code[i + 1].IsStloc()
                || (code[i + 2].opcode != OpCodes.Ldloca && code[i + 2].opcode != OpCodes.Ldloca_S)
                || code[i + 3].opcode != OpCodes.Constrained
                || !code[i + 4].Calls(toString))
                continue;

            // A branch to one of the removed instructions would break the method
            if (code.Skip(i + 1).Take(4).Any(c => c.labels.Count > 0 || c.blocks.Count > 0))
                continue;

            code[i].opcode = OpCodes.Call;
            code[i].operand = labelText;
            for (var j = i + 1; j <= i + 4; j++)
            {
                code[j].opcode = OpCodes.Nop;
                code[j].operand = null;
            }

            replacements++;
        }

        if (replacements != ExpectedLabelTextReplacements)
            throw new InvalidOperationException(
                $"Found {replacements} alert texts in ASDControlDX.PaintLabel, and expected " +
                $"{ExpectedLabelTextReplacements}. This version of vatSys is not supported.");

        return code;
    }

    // Called by ASDControlDX.PaintLabel in place of alert.Type.ToString()
    static string LabelText(object alert)
    {
        var bridge = AlertsBridge.Current;
        if (bridge is null)
            return "";

        try
        {
            return bridge.GetLabelText(alert);
        }
        catch (Exception ex)
        {
            bridge.LogPatchError(nameof(LabelText), ex);
            return "";
        }
    }

    static bool Run(string place, Action<AlertsBridge> action)
    {
        if (AlertsBridge.Current is not { } bridge)
            return true;

        try
        {
            action(bridge);
            return false;
        }
        catch (Exception ex)
        {
            bridge.LogPatchError(place, ex);
            return true;
        }
    }

    static bool Run<T>(string place, Func<AlertsBridge, T> func, ref T __result)
    {
        if (AlertsBridge.Current is not { } bridge)
            return true;

        try
        {
            __result = func(bridge);
            return false;
        }
        catch (Exception ex)
        {
            bridge.LogPatchError(place, ex);
            return true;
        }
    }
}
