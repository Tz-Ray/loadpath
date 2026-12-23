using System.Reflection;

namespace Loadpath.Ifc.Tests;

/// <summary>
/// Public models that scripts/fetch-samples.sh downloads into the folder data. They are not part of the repository.
/// </summary>
internal static class Samples
{
    private static readonly string Folder =
        typeof(Samples).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "Samples").Value!;

    /// <summary>The path of a sample. Skips the running test if it was not downloaded.</summary>
    public static string PathOf(string file)
    {
        string path = Path.Combine(Folder, file);
        Assert.SkipUnless(File.Exists(path), $"data/{file} is not there; scripts/fetch-samples.sh downloads it");
        return path;
    }
}
