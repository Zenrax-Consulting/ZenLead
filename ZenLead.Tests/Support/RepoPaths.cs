namespace ZenLead.Tests.Support;

/// <summary>
/// Source-tree paths for tests that read or rewrite checked-in files (the endpoint inventory, the OpenAPI snapshot, ZenLead.Api.http).
/// Found by walking up from the test binaries to the folder that holds <c>ZenLead.slnx</c>, so it works from any worktree.
/// </summary>
public static class RepoPaths
{
    private static readonly Lazy<string> RootLazy = new(() =>
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "ZenLead.slnx"))) return dir.FullName;
        throw new InvalidOperationException($"ZenLead.slnx not found above {AppContext.BaseDirectory}.");
    });

    public static string Root => RootLazy.Value;
    public static string TestsProject => Path.Combine(Root, "ZenLead.Tests");
    public static string ApiProject => Path.Combine(Root, "ZenLead.Api");

    /// <summary><c>UPDATE_SNAPSHOTS=1</c>: snapshot tests rewrite their checked-in file instead of failing.</summary>
    public static bool UpdateSnapshots => Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1";
}
