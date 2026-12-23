using System.Globalization;
using System.Resources;
using System.Threading;
using ClubControl.Shared;

namespace ClubControl.Server.Resources;

/// <summary>
/// Admin panel UI text (SPEC section 10: all UI text in .resx files). Strings.resx is the neutral/English
/// base; Strings.ru.resx and Strings.uz.resx are satellite translations picked by <see cref="Apply"/>.
/// </summary>
public static class Strings
{
    private static readonly ResourceManager Manager = new(typeof(Strings).FullName!, typeof(Strings).Assembly);

    private static CultureInfo? _culture;

    /// <summary>
    /// The language of the panel. Kept here and not only in the thread's own culture: .NET puts that one back to the language of
    /// Windows as soon as an async method (like the one that starts the panel) has ended.
    /// </summary>
    public static CultureInfo Culture => _culture ?? CultureInfo.CurrentUICulture;

    /// <summary>From now on every <see cref="Get"/> call returns this language.</summary>
    public static void Apply(AdminPanelLanguage language)
    {
        var cultureName = language switch
        {
            AdminPanelLanguage.Uzbek => "uz",
            _ => "ru"
        };

        var culture = new CultureInfo(cultureName);
        _culture = culture;
        CultureInfo.CurrentUICulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
    }

    public static string Get(string key) => Manager.GetString(key, Culture) ?? key;

    public static string Format(string key, params object[] args) =>
        string.Format(Get(key), args);

    /// <summary>How the admin refers to one resource: its chosen name if it is a named Other resource, otherwise "PC #n".</summary>
    public static string ResourceLabel(ResourceKind kind, string name, int? number) =>
        name != "" && (kind == ResourceKind.Other || number is null) ? name : Format("PcNumberFormat", number?.ToString() ?? "–");

    public static string ResourceKindName(ResourceKind kind) => kind switch
    {
        ResourceKind.Other => Get("KindOther"),
        _ => Get("KindComputer")
    };

    public static string LockScreenLanguageName(LockScreenLanguage language) => language switch
    {
        LockScreenLanguage.Russian => Get("LangRussian"),
        LockScreenLanguage.Uzbek => Get("LangUzbek"),
        _ => Get("LangEnglish")
    };

    public static string AdminPanelLanguageName(AdminPanelLanguage language) => language switch
    {
        AdminPanelLanguage.Uzbek => Get("LangUzbek"),
        _ => Get("LangRussian")
    };

    public static string AfterSessionActionName(AfterSessionAction action) => action switch
    {
        AfterSessionAction.Restart => Get("AfterSessionRestart"),
        AfterSessionAction.Shutdown => Get("AfterSessionShutdown"),
        _ => Get("AfterSessionClose")
    };

    public static string PcStateName(PcState state, bool isConfigured) => !isConfigured
        ? Get("StateNewPc")
        : state switch
        {
            PcState.Free => Get("StateFree"),
            PcState.Locked => Get("StateLocked"),
            PcState.PrepaySession => Get("StatePrepay"),
            PcState.PostpaySession => Get("StatePostpay"),
            PcState.LimitReached => Get("StateLimitReached"),
            PcState.ManualUnlocked => Get("StateManualUnlocked"),
            _ => state.ToString()
        };

    public static string SessionTypeName(SessionType type, bool isFree) => isFree
        ? Get("SessionFree")
        : type switch
        {
            SessionType.Prepay => Get("StatePrepay"),
            SessionType.Postpay => Get("StatePostpay"),
            _ => Get("SessionFree")
        };
}
