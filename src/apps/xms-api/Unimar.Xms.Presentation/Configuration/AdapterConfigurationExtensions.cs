using NetEscapades.Configuration.Yaml;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Presentation.Configuration;

/// <summary>
/// Configuración por adaptador (D-012): un archivo por adaptador, <c>&lt;CÓDIGO&gt;.json</c> (por defecto) o
/// <c>&lt;CÓDIGO&gt;.yaml</c>/<c>.yml</c> (opcional), dentro de <c>config/adapters</c>. Ambos formatos llevan el mismo modelo
/// (<c>Xms:Adapters:&lt;CÓDIGO&gt;:*</c>) y un adaptador usa <b>un solo formato</b>: si hay dos archivos del mismo código, el host
/// no arranca. Los secretos no van en estos archivos (S-43): llegan por referencia desde el entorno.
/// </summary>
public static class AdapterConfigurationExtensions
{
    private static readonly string[] JsonExtensions = [".json"];
    private static readonly string[] YamlExtensions = [".yaml", ".yml"];

    /// <summary>Agrega los archivos de adaptador de <paramref name="directory"/>; si el directorio no existe, no hace nada.</summary>
    public static IConfigurationBuilder AddXmsAdapterFiles(this IConfigurationBuilder builder, string directory)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!Directory.Exists(directory))
        {
            return builder;
        }

        var files = Directory.EnumerateFiles(directory)
            .Select(path => (Path: path, Extension: Path.GetExtension(path).ToLowerInvariant(), Name: Path.GetFileNameWithoutExtension(path)))
            .Where(file => JsonExtensions.Contains(file.Extension) || YamlExtensions.Contains(file.Extension))
            .OrderBy(file => file.Name, StringComparer.Ordinal)
            .ToList();

        RequireValidNames(files.Select(file => file.Name));
        RequireSingleFormat(files.Select(file => file.Name));
        foreach (var file in files)
        {
            _ = JsonExtensions.Contains(file.Extension)
                ? builder.AddJsonFile(file.Path, optional: false, reloadOnChange: false)
                : builder.AddYamlFile(file.Path, optional: false, reloadOnChange: false);
        }

        return builder;
    }

    private static void RequireValidNames(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (AdapterCode.Create(name).IsFailure)
            {
                throw new InvalidOperationException($"El archivo de configuración «{name}» no se llama como un código de adaptador (<SIS>-<FAM>-<NN>).");
            }
        }
    }

    private static void RequireSingleFormat(IEnumerable<string> names)
    {
        var repeated = names.GroupBy(name => name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1).Select(group => group.Key).ToList();
        if (repeated.Count > 0)
        {
            throw new InvalidOperationException(
                $"Un adaptador usa un solo formato de configuración (JSON o YAML); hay dos archivos para: {string.Join(", ", repeated)}.");
        }
    }
}
