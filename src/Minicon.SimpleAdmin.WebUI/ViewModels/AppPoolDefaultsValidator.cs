using Minicon.SimpleAdmin.Models.Config;

namespace Minicon.SimpleAdmin.WebUI.ViewModels;

/// <summary>
/// Validates the global AppPool defaults (<c>features.appPools.defaults</c>).
/// <para>
/// The same rules as for the per-pool thresholds apply: both memory values must be greater than
/// zero and the warning threshold must be lower than the critical threshold. The uptime value
/// keeps its documented meaning "0 = disabled" and is therefore not checked for a minimum.
/// </para>
/// </summary>
public static class AppPoolDefaultsValidator
{
    /// <summary>
    /// Validates the global defaults.
    /// </summary>
    /// <returns>
    /// The error messages (German) with the name of the offending field
    /// (<c>MemoryWarningMB</c>/<c>MemoryCriticalMB</c>). Empty when everything is valid.
    /// </returns>
    public static IReadOnlyList<AppPoolDefaultsError> Validate(AppPoolDefaults? defaults)
    {
        var errors = new List<AppPoolDefaultsError>();
        if (defaults == null) return errors;

        var warning = defaults.MemoryWarningMB;
        var critical = defaults.MemoryCriticalMB;

        if (warning <= 0)
        {
            errors.Add(new AppPoolDefaultsError("MemoryWarningMB",
                "Die globale Speicher-Warngrenze muss größer als 0 MB sein."));
        }

        if (critical <= 0)
        {
            errors.Add(new AppPoolDefaultsError("MemoryCriticalMB",
                "Die globale Speicher-Kritischgrenze muss größer als 0 MB sein."));
        }

        if (warning > 0 && critical > 0 && warning >= critical)
        {
            errors.Add(new AppPoolDefaultsError("MemoryWarningMB",
                $"Die globale Speicher-Warngrenze ({warning} MB) muss kleiner als die globale Kritischgrenze ({critical} MB) sein."));
        }

        return errors;
    }
}

/// <summary>
/// A validation error of the global AppPool defaults: the field name for the ModelState and the
/// German message.
/// </summary>
public record AppPoolDefaultsError(string Field, string Message);
