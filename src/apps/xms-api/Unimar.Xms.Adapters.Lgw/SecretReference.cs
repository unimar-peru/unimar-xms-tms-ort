namespace Unimar.Xms.Adapters.Lgw;

/// <summary>Una referencia a un secreto: <c>env:NOMBRE</c> o <c>file:/ruta</c>. Lo único que viaja en la configuración (S-43).</summary>
public static class SecretReference
{
    /// <summary>Prefijo de referencia a variable de entorno.</summary>
    public const string EnvironmentScheme = "env:";

    /// <summary>Prefijo de referencia a archivo (por ejemplo un secreto montado por el orquestador).</summary>
    public const string FileScheme = "file:";

    /// <summary>Si el texto es una referencia con esquema y destino (no un valor suelto).</summary>
    public static bool IsReference(string? text) =>
        !string.IsNullOrWhiteSpace(text)
        && (Target(text, EnvironmentScheme) is { Length: > 0 } || Target(text, FileScheme) is { Length: > 0 });

    internal static string? Target(string text, string scheme) =>
        text.StartsWith(scheme, StringComparison.Ordinal) ? text[scheme.Length..].Trim() : null;
}

/// <summary>Resuelve una referencia a su valor en el momento de usarla; el valor no se guarda ni se escribe en ningún registro.</summary>
public interface ISecretResolver
{
    /// <summary>El valor del secreto; lanza si la referencia no resuelve (sin incluir ningún valor en el mensaje).</summary>
    string Resolve(string reference);
}

/// <summary>Resuelve <c>env:</c> desde variables de entorno y <c>file:</c> desde un archivo de texto.</summary>
public sealed class EnvironmentFileSecretResolver(Func<string, string?> environment, Func<string, string?> readFile) : ISecretResolver
{
    /// <summary>Resolvedor con el entorno y el sistema de archivos reales.</summary>
    public static EnvironmentFileSecretResolver Default { get; } = new(
        Environment.GetEnvironmentVariable,
        path => File.Exists(path) ? File.ReadAllText(path) : null);

    /// <inheritdoc />
    public string Resolve(string reference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        var value = reference switch
        {
            _ when SecretReference.Target(reference, SecretReference.EnvironmentScheme) is { } name => environment(name),
            _ when SecretReference.Target(reference, SecretReference.FileScheme) is { } path => readFile(path)?.Trim(),
            _ => null,
        };
        return string.IsNullOrEmpty(value)
            ? throw new InvalidOperationException($"La referencia de secreto «{reference}» no resuelve a ningún valor.")
            : value;
    }
}
