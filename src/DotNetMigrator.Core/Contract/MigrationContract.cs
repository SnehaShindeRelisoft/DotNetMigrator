namespace DotNetMigrator.Core.Contract;

/// <summary>
/// Phase 0 product contract. Later phases are judged against this, not against "convert every app".
/// </summary>
public static class MigrationContract
{
    public const string TargetTfm = "net10.0";

    public const string SuccessDefinition =
        "Supported repositories restore, build, and (when tests exist and tests are enabled) pass tests on net10.0, with a named leftover list. " +
        "This is not a guarantee of production behavior equivalence.";

    public static readonly IReadOnlyList<string> InScope =
    [
        "Class libraries (legacy csproj and SDK-style)",
        "Console applications",
        "Test projects",
        "SDK-style apps already on net6.0 / net7.0 / net8.0 / net9.0 (TFM and package pin to net10.0)",
        "Simple .NET Framework libraries without web/WCF/remoting stacks",
    ];

    public static readonly IReadOnlyList<string> BestEffort =
    [
        "ASP.NET MVC 5 / Web API 2: optional host stub and leftover API report, not a full rewrite",
    ];

    public static readonly IReadOnlyList<string> OutOfScope =
    [
        "WebForms (.aspx, viewstate, page lifecycle)",
        "ASMX",
        "WCF (especially sessions, transactions, wsHttp)",
        "Remoting, AppDomains, Code Access Security",
        "Faithful HttpModules / HttpHandlers / Global.asax → ASP.NET Core pipeline",
        "HttpContext.Current / ambient static context as a 1:1 port",
        "Closed-source Framework-only assemblies with no net10 build",
        "Runtime, security, and UX equivalence without human review",
    ];

    public static readonly IReadOnlyDictionary<int, string> ExitCodes = new Dictionary<int, string>
    {
        [0] = "Analyze: all discovered projects are upgradable. Migrate: safety and final build passed.",
        [1] = "Usage error, no projects, unsupported halt, safety failure, or an enabled gate failed. Never treat this as success.",
    };

    public static string Render()
    {
        var lines = new List<string>
        {
            "DotNetMigrator — Phase 0 contract",
            "",
            "Success: " + SuccessDefinition,
            "Default target TFM: " + TargetTfm,
            "",
            "In scope:",
        };

        lines.AddRange(InScope.Select(item => "  - " + item));
        lines.Add("");
        lines.Add("Best effort:");
        lines.AddRange(BestEffort.Select(item => "  - " + item));
        lines.Add("");
        lines.Add("Out of scope (detect and report; do not fake a conversion):");
        lines.AddRange(OutOfScope.Select(item => "  - " + item));
        lines.Add("");
        lines.Add("Exit codes:");
        foreach (var pair in ExitCodes)
        {
            lines.Add($"  {pair.Key} — {pair.Value}");
        }

        lines.Add("");
        lines.Add("Golden fixtures: fixtures/ (see fixtures/expected-outcomes.json).");
        lines.Add("Pre-migration baseline build/tests are best-effort; comparison runs only when captured.");
        lines.Add("AI is a capped last-resort compiler mop with git rollback, not the migrator.");
        lines.Add("Static System.Web string replace is not the main engine.");
        lines.Add("Exit 0 only if enabled gates pass. Never print SUCCESS on a red build.");
        return string.Join(Environment.NewLine, lines);
    }
}
