using System.Xml.Linq;

namespace Unimar.Xms.Presentation.IntegrationTest.Arquitectura;

/// <summary>Un proyecto de la solución, leído de su .csproj: lo que declara, no lo que el compilador usó.</summary>
internal sealed record ProjectInfo(string Name, IReadOnlyList<string> ProjectReferences, IReadOnlyList<string> PackageReferences);

/// <summary>Descubre los proyectos de la solución subiendo desde el binario hasta <c>Unimar.Xms.slnx</c>.</summary>
internal static class SolutionLayout
{
    private const string SolutionFile = "Unimar.Xms.slnx";

    public static IReadOnlyList<ProjectInfo> Projects()
    {
        var root = FindRoot();
        return [.. Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(Read)
            .OrderBy(project => project.Name, StringComparer.Ordinal)];
    }

    /// <summary>La carpeta de la solución (<c>src/apps/xms-api</c>).</summary>
    public static string RootDirectory() => FindRoot();

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, SolutionFile)))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException($"No se encontró {SolutionFile} sobre {AppContext.BaseDirectory}.");
    }

    private static ProjectInfo Read(string path)
    {
        var document = XDocument.Load(path);
        return new ProjectInfo(
            Path.GetFileNameWithoutExtension(path),
            Include(document, "ProjectReference").Select(Path.GetFileNameWithoutExtension).OfType<string>().ToList(),
            Include(document, "PackageReference").ToList());
    }

    private static IEnumerable<string> Include(XDocument document, string element) =>
        document.Descendants(element).Select(e => (string?)e.Attribute("Include")).OfType<string>();
}
