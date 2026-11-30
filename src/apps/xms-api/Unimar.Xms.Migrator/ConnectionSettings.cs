using Microsoft.Data.SqlClient;

namespace Unimar.Xms.Migrator;

/// <summary>
/// Origen de la cadena de conexión: SOLO el entorno (S-43). <c>ConnectionStrings__Xms</c> tiene precedencia sobre
/// <c>XMS_MIGRATIONS_CONNECTION</c> (la misma variable que usa <c>dotnet ef</c>). El valor jamás se imprime.
/// </summary>
internal static class ConnectionSettings
{
    public const string PrimaryVariable = "ConnectionStrings__Xms";

    public const string FallbackVariable = "XMS_MIGRATIONS_CONNECTION";

    /// <summary>La cadena del entorno, o <c>null</c> si ninguna variable está definida.</summary>
    public static string? Resolve(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        foreach (var name in new[] { PrimaryVariable, FallbackVariable })
        {
            var value = environment(name);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>La cadena es analizable (no abre conexión).</summary>
    public static bool TryParse(string connectionString, out SqlConnectionStringBuilder? builder)
    {
        try
        {
            builder = new SqlConnectionStringBuilder(connectionString);
            return true;
        }
        catch (ArgumentException)
        {
            builder = null;
            return false;
        }
    }

    /// <summary>Quita de un texto la cadena completa y la contraseña, por si el proveedor los hubiera incluido.</summary>
    public static string Redact(string text, string connectionString)
    {
        var result = text.Replace(connectionString, "***", StringComparison.Ordinal);
        if (TryParse(connectionString, out var builder) && !string.IsNullOrEmpty(builder!.Password))
        {
            result = result.Replace(builder.Password, "***", StringComparison.Ordinal);
        }

        return result;
    }
}
