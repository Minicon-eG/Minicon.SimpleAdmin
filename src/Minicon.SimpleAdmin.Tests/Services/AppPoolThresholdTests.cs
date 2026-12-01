using System.Text.Json;
using FluentAssertions;
using Minicon.SimpleAdmin.Checkers;
using Minicon.SimpleAdmin.Models.Config;
using Minicon.SimpleAdmin.WebUI.ViewModels;

namespace Minicon.SimpleAdmin.Tests.Services;

/// <summary>
/// P8 – AppPools: per-pool thresholds in the WebUI.
/// Covers the checker override resolution (exact name before wildcard), the view model roundtrip
/// in both modes (including the preservation of unknown fields) and the server-side validation.
/// </summary>
public class AppPoolThresholdTests
{
    // ── Checker: override resolution (exact name before wildcard) ──────────────

    [Fact]
    public void ResolveOverride_ExactName_Wins()
    {
        var config = new AppPoolChecksConfig
        {
            Enabled = true,
            Pools =
            [
                new AppPoolConfig { Name = "ConfigService*", MemoryWarningMB = 800, Enabled = true },
                new AppPoolConfig { Name = "ConfigServiceA", MemoryWarningMB = 100, Enabled = true }
            ]
        };

        var result = AppPoolChecker.ResolveOverride(config, "ConfigServiceA");

        result.Should().NotBeNull();
        result!.MemoryWarningMB.Should().Be(100);
    }

    [Fact]
    public void ResolveOverride_ExactName_CaseInsensitive()
    {
        var config = new AppPoolChecksConfig
        {
            Enabled = true,
            Pools = [new AppPoolConfig { Name = "DefaultAppPool", MemoryWarningMB = 123, Enabled = true }]
        };

        var result = AppPoolChecker.ResolveOverride(config, "defaultapppool");

        result.Should().NotBeNull();
        result!.MemoryWarningMB.Should().Be(123);
    }

    [Fact]
    public void ResolveOverride_NoExactMatch_UsesWildcard()
    {
        var config = new AppPoolChecksConfig
        {
            Enabled = true,
            Pools = [new AppPoolConfig { Name = "ConfigService*", MemoryWarningMB = 800, Enabled = true }]
        };

        var result = AppPoolChecker.ResolveOverride(config, "ConfigServiceA");

        result.Should().NotBeNull();
        result!.Name.Should().Be("ConfigService*");
        result.MemoryWarningMB.Should().Be(800);
    }

    [Fact]
    public void ResolveOverride_MultipleWildcards_FirstInListOrderWins()
    {
        var config = new AppPoolChecksConfig
        {
            Enabled = true,
            Pools =
            [
                new AppPoolConfig { Name = "*Service*", MemoryWarningMB = 111, Enabled = true },
                new AppPoolConfig { Name = "ConfigService*", MemoryWarningMB = 222, Enabled = true }
            ]
        };

        var result = AppPoolChecker.ResolveOverride(config, "ConfigServiceA");

        result.Should().NotBeNull();
        result!.MemoryWarningMB.Should().Be(111);
    }

    [Fact]
    public void ResolveOverride_ExactMatchAfterWildcard_StillWins()
    {
        // The exact entry comes *after* the wildcard in the list – the exact name still wins.
        var config = new AppPoolChecksConfig
        {
            Enabled = true,
            Pools =
            [
                new AppPoolConfig { Name = "*Service*", MemoryWarningMB = 111, Enabled = true },
                new AppPoolConfig { Name = "ConfigServiceA", MemoryWarningMB = 222, Enabled = true }
            ]
        };

        var result = AppPoolChecker.ResolveOverride(config, "ConfigServiceA");

        result.Should().NotBeNull();
        result!.MemoryWarningMB.Should().Be(222);
    }

    [Fact]
    public void ResolveOverride_DisabledEntry_IsIgnored()
    {
        var config = new AppPoolChecksConfig
        {
            Enabled = true,
            Pools = [new AppPoolConfig { Name = "ConfigServiceA", MemoryWarningMB = 222, Enabled = false }]
        };

        AppPoolChecker.ResolveOverride(config, "ConfigServiceA").Should().BeNull();
    }

    [Fact]
    public void ResolveOverride_DisabledWildcard_DoesNotMaskEnabledExact()
    {
        var config = new AppPoolChecksConfig
        {
            Enabled = true,
            Pools =
            [
                new AppPoolConfig { Name = "ConfigService*", MemoryWarningMB = 111, Enabled = false },
                new AppPoolConfig { Name = "ConfigServiceA", MemoryWarningMB = 222, Enabled = true }
            ]
        };

        var result = AppPoolChecker.ResolveOverride(config, "ConfigServiceA");

        result.Should().NotBeNull();
        result!.MemoryWarningMB.Should().Be(222);
    }

    [Fact]
    public void ResolveOverride_NoMatch_ReturnsNull()
    {
        var config = new AppPoolChecksConfig
        {
            Enabled = true,
            Pools = [new AppPoolConfig { Name = "ConfigService*", MemoryWarningMB = 800, Enabled = true }]
        };

        AppPoolChecker.ResolveOverride(config, "DefaultAppPool").Should().BeNull();
    }

    [Fact]
    public void ResolveOverride_EmptyPools_ReturnsNull()
    {
        var config = new AppPoolChecksConfig { Enabled = true };

        AppPoolChecker.ResolveOverride(config, "DefaultAppPool").Should().BeNull();
    }

    [Fact]
    public void MatchesWildcard_Patterns_BehaveAsExpected()
    {
        AppPoolChecker.MatchesWildcard("ConfigServiceA", "ConfigService*").Should().BeTrue();
        AppPoolChecker.MatchesWildcard("ConfigServiceA", "*Service*").Should().BeTrue();
        AppPoolChecker.MatchesWildcard("ConfigServiceA", "*_Dev").Should().BeFalse();
        AppPoolChecker.MatchesWildcard("ConfigServiceA", "ConfigServiceA").Should().BeTrue();
        AppPoolChecker.MatchesWildcard("ConfigServiceA", "configservicea").Should().BeTrue();
    }

    // ── ViewModel: roundtrip in both modes ───────────────────────────────────

    [Fact]
    public void ToAppPoolChecksConfig_ManualMode_SavesThresholds()
    {
        var vm = new AppPoolChecksViewModel
        {
            Enabled = true,
            DiscoverAll = false,
            Pools =
            [
                new AppPoolOverrideRowViewModel
                {
                    Name = "ConfigServiceA",
                    MemoryWarningMB = 1000,
                    MemoryCriticalMB = 2000,
                    UptimeWarningHours = 24
                }
            ]
        };

        var config = vm.ToAppPoolChecksConfig();

        config.Pools.Should().ContainSingle();
        config.Pools[0].Name.Should().Be("ConfigServiceA");
        config.Pools[0].MemoryWarningMB.Should().Be(1000);
        config.Pools[0].MemoryCriticalMB.Should().Be(2000);
        config.Pools[0].UptimeWarningHours.Should().Be(24);
        config.Pools[0].Enabled.Should().BeTrue();
    }

    [Fact]
    public void ToAppPoolChecksConfig_AutoDiscovery_KeepsOverrides()
    {
        // In the auto-discovery mode the pools are only overrides – they must survive the save.
        var vm = new AppPoolChecksViewModel
        {
            Enabled = true,
            DiscoverAll = true,
            Overrides =
            [
                new AppPoolOverrideRowViewModel
                {
                    Name = "ConfigService*",
                    MemoryWarningMB = 1000,
                    MemoryCriticalMB = 2000
                }
            ]
        };

        var config = vm.ToAppPoolChecksConfig();

        config.DiscoverAll.Should().BeTrue();
        config.Pools.Should().ContainSingle();
        config.Pools[0].Name.Should().Be("ConfigService*");
        config.Pools[0].MemoryWarningMB.Should().Be(1000);
    }

    [Fact]
    public void ToAppPoolChecksConfig_SwitchingMode_DoesNotLoseValues()
    {
        // Values entered in the manual mode must not be lost when the mode is switched.
        var vm = new AppPoolChecksViewModel
        {
            Enabled = true,
            DiscoverAll = false,
            Pools = [new AppPoolOverrideRowViewModel { Name = "PoolA", MemoryWarningMB = 1000 }],
            Overrides = [new AppPoolOverrideRowViewModel { Name = "PoolB", MemoryCriticalMB = 3000 }]
        };

        var manual = vm.ToAppPoolChecksConfig();
        manual.Pools.Should().ContainSingle();
        manual.Pools[0].Name.Should().Be("PoolA");

        vm.DiscoverAll = true;
        var auto = vm.ToAppPoolChecksConfig();
        auto.Pools.Should().ContainSingle();
        auto.Pools[0].Name.Should().Be("PoolB");
    }

    [Fact]
    public void ToAppPoolChecksConfig_EmptyName_IsDropped()
    {
        var vm = new AppPoolChecksViewModel
        {
            Enabled = true,
            DiscoverAll = false,
            Pools =
            [
                new AppPoolOverrideRowViewModel { Name = "PoolA" },
                new AppPoolOverrideRowViewModel { Name = "   " },
                new AppPoolOverrideRowViewModel { Name = string.Empty }
            ]
        };

        var config = vm.ToAppPoolChecksConfig();

        config.Pools.Should().ContainSingle();
        config.Pools[0].Name.Should().Be("PoolA");
    }

    [Fact]
    public void ToAppPoolChecksConfig_PreservesDisplayNameAndEnabled()
    {
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools =
            [
                new AppPoolConfig
                {
                    Name = "PoolA",
                    DisplayName = "Pool A (Anzeige)",
                    Enabled = false,
                    MemoryWarningMB = 500
                }
            ]
        };

        var vm = AppPoolChecksViewModel.FromAppPoolChecksConfig(original);
        vm.Pools[0].MemoryWarningMB.Should().Be(500);
        vm.Pools[0].Enabled.Should().BeFalse();

        // The form posts the row again – the display name and the disabled state stay untouched.
        var config = vm.ToAppPoolChecksConfig(original);

        config.Pools.Should().ContainSingle();
        config.Pools[0].DisplayName.Should().Be("Pool A (Anzeige)");
        config.Pools[0].Enabled.Should().BeFalse();
        config.Pools[0].MemoryWarningMB.Should().Be(500);
    }

    [Fact]
    public void ToAppPoolChecksConfig_EnabledNotPosted_FallsBackToActive()
    {
        // Das Formular postet den Aktivierungsstatus als verstecktes Feld – für jede gerenderte
        // Zeile ist er damit immer vorhanden. Fehlt er (z.B. weil die Zeile nicht aus dem
        // Formular stammt), gilt der Vorgabewert "aktiv"; der Zustand eines anderen Eintrags
        // wird nicht geerbt.
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools = [new AppPoolConfig { Name = "PoolA", Enabled = false }]
        };

        var vm = new AppPoolChecksViewModel
        {
            Enabled = true,
            DiscoverAll = false,
            Pools = [new AppPoolOverrideRowViewModel { Name = "PoolA", Enabled = null }]
        };

        var config = vm.ToAppPoolChecksConfig(original);

        config.Pools.Should().ContainSingle();
        config.Pools[0].Enabled.Should().BeTrue();
    }

    [Fact]
    public void ToAppPoolChecksConfig_EnabledPosted_Wins()
    {
        // A posted value wins over the existing state.
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools = [new AppPoolConfig { Name = "PoolA", Enabled = false }]
        };

        var vm = new AppPoolChecksViewModel
        {
            Enabled = true,
            DiscoverAll = false,
            Pools = [new AppPoolOverrideRowViewModel { Name = "PoolA", Enabled = true }]
        };

        var config = vm.ToAppPoolChecksConfig(original);

        config.Pools.Should().ContainSingle();
        config.Pools[0].Enabled.Should().BeTrue();
    }

    [Fact]
    public void ToAppPoolChecksConfig_NewEntry_IsEnabled()
    {
        var vm = new AppPoolChecksViewModel
        {
            Enabled = true,
            DiscoverAll = false,
            Pools = [new AppPoolOverrideRowViewModel { Name = "PoolA" }]
        };

        var config = vm.ToAppPoolChecksConfig();

        config.Pools.Should().ContainSingle();
        config.Pools[0].Enabled.Should().BeTrue();
    }

    [Fact]
    public void ToAppPoolChecksConfig_PreservesUnknownFields()
    {
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools =
            [
                new AppPoolConfig { Name = "PoolA", MemoryWarningMB = 500 }
            ]
        };
        original.Pools[0].ExtensionData["customField"] =
            JsonDocument.Parse("\"keep-me\"").RootElement.Clone();

        var vm = AppPoolChecksViewModel.FromAppPoolChecksConfig(original);
        vm.Pools[0].UnknownFieldsJson.Should().NotBeNullOrEmpty();

        var config = vm.ToAppPoolChecksConfig(original);

        config.Pools.Should().ContainSingle();
        config.Pools[0].ExtensionData.Should().ContainKey("customField");
        config.Pools[0].ExtensionData["customField"].GetString().Should().Be("keep-me");
    }

    [Fact]
    public void FromAppPoolChecksConfig_ManualMode_FillsPoolRows()
    {
        var config = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools =
            [
                new AppPoolConfig { Name = "PoolA", MemoryWarningMB = 800, MemoryCriticalMB = 1600, UptimeWarningHours = 12 }
            ]
        };

        var vm = AppPoolChecksViewModel.FromAppPoolChecksConfig(config);

        vm.DiscoverAll.Should().BeFalse();
        vm.Pools.Should().ContainSingle();
        vm.Pools[0].Name.Should().Be("PoolA");
        vm.Pools[0].MemoryWarningMB.Should().Be(800);
        vm.Pools[0].MemoryCriticalMB.Should().Be(1600);
        vm.Pools[0].UptimeWarningHours.Should().Be(12);
        vm.Overrides.Should().BeEmpty();
        vm.ManualPools.Should().ContainSingle().Which.Should().Be("PoolA");
    }

    [Fact]
    public void FromAppPoolChecksConfig_AutoDiscovery_FillsOverrideRows()
    {
        var config = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = true,
            Pools = [new AppPoolConfig { Name = "ConfigService*", MemoryWarningMB = 900 }]
        };

        var vm = AppPoolChecksViewModel.FromAppPoolChecksConfig(config);

        vm.DiscoverAll.Should().BeTrue();
        vm.Overrides.Should().ContainSingle();
        vm.Overrides[0].Name.Should().Be("ConfigService*");
        vm.Overrides[0].MemoryWarningMB.Should().Be(900);
        vm.Pools.Should().BeEmpty();
    }

    [Fact]
    public void FromToRoundtrip_KeepsThresholds()
    {
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools =
            [
                new AppPoolConfig { Name = "PoolA", MemoryWarningMB = 111, MemoryCriticalMB = 222, UptimeWarningHours = 33 }
            ]
        };

        var roundtrip = AppPoolChecksViewModel
            .FromAppPoolChecksConfig(original)
            .ToAppPoolChecksConfig(original);

        roundtrip.Pools.Should().ContainSingle();
        roundtrip.Pools[0].MemoryWarningMB.Should().Be(111);
        roundtrip.Pools[0].MemoryCriticalMB.Should().Be(222);
        roundtrip.Pools[0].UptimeWarningHours.Should().Be(33);
    }

    [Fact]
    public void ToAppPoolChecksConfig_AutoDiscovery_WithoutPostedRows_KeepsExistingOverrides()
    {
        // The auto-discovery mode has no override section yet (old form) – the existing overrides
        // must not be lost on save.
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = true,
            Pools =
            [
                new AppPoolConfig { Name = "ConfigService*", MemoryWarningMB = 900, MemoryCriticalMB = 1800 }
            ]
        };

        var vm = AppPoolChecksViewModel.FromAppPoolChecksConfig(original);
        vm.Overrides = new List<AppPoolOverrideRowViewModel>();
        // The old form does not post the marker.
        vm.OverridesPosted = false;

        var config = vm.ToAppPoolChecksConfig(original);

        config.DiscoverAll.Should().BeTrue();
        config.Pools.Should().ContainSingle();
        config.Pools[0].Name.Should().Be("ConfigService*");
        config.Pools[0].MemoryWarningMB.Should().Be(900);
        config.Pools[0].MemoryCriticalMB.Should().Be(1800);
    }

    [Fact]
    public void ToAppPoolChecksConfig_AutoDiscovery_PostedMarkerWithEmptyList_SavesEmptyList()
    {
        // The new form posts the marker. An empty override list then means "no overrides" –
        // the last entry must be removable and the manual entries must not reappear.
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = true,
            Pools =
            [
                new AppPoolConfig { Name = "ConfigService*", MemoryWarningMB = 900, MemoryCriticalMB = 1800 }
            ]
        };

        var vm = AppPoolChecksViewModel.FromAppPoolChecksConfig(original);
        vm.Overrides = new List<AppPoolOverrideRowViewModel>();
        vm.OverridesPosted = true;

        var config = vm.ToAppPoolChecksConfig(original);

        config.DiscoverAll.Should().BeTrue();
        config.Pools.Should().BeEmpty("der Merkmal-Feld bedeutet: die Liste ist leer");
    }

    [Fact]
    public void ToAppPoolChecksConfig_ManualMode_PostedMarkerWithEmptyList_SavesEmptyList()
    {
        // The same applies to the manual mode: with the marker an empty list is saved empty.
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools = [new AppPoolConfig { Name = "PoolA", MemoryWarningMB = 900 }]
        };

        var vm = AppPoolChecksViewModel.FromAppPoolChecksConfig(original);
        vm.Pools = new List<AppPoolOverrideRowViewModel>();
        vm.PoolsPosted = true;

        var config = vm.ToAppPoolChecksConfig(original);

        config.Pools.Should().BeEmpty();
    }

    [Fact]
    public void ToAppPoolChecksConfig_ManualMode_WithoutPostedMarker_KeepsExistingPools()
    {
        // Old form (only the plain name list): the existing entries stay unchanged.
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools = [new AppPoolConfig { Name = "PoolA", MemoryWarningMB = 900 }]
        };

        var vm = AppPoolChecksViewModel.FromAppPoolChecksConfig(original);
        vm.Pools = new List<AppPoolOverrideRowViewModel>();
        vm.PoolsPosted = false;
        vm.ManualPools = ["PoolA"];

        var config = vm.ToAppPoolChecksConfig(original);

        config.Pools.Should().ContainSingle();
        config.Pools[0].MemoryWarningMB.Should().Be(900);
    }

    [Fact]
    public void ToAppPoolChecksConfig_LegacyNameList_StillWorks()
    {
        // Compatibility: an old form only posts the plain name list.
        var vm = new AppPoolChecksViewModel
        {
            Enabled = true,
            DiscoverAll = false,
            ManualPools = ["PoolA", "PoolB"]
        };

        var config = vm.ToAppPoolChecksConfig();

        config.Pools.Should().HaveCount(2);
        config.Pools.Select(p => p.Name).Should().BeEquivalentTo(["PoolA", "PoolB"]);
        config.Pools.Should().OnlyContain(p => p.Enabled);
    }

    [Fact]
    public void ToAppPoolChecksConfig_LegacyNameList_KeepsExistingThresholds()
    {
        // The old form has no threshold fields – the existing values must not be lost.
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools =
            [
                new AppPoolConfig
                {
                    Name = "PoolA",
                    DisplayName = "Pool A",
                    MemoryWarningMB = 800,
                    MemoryCriticalMB = 1600,
                    UptimeWarningHours = 12
                }
            ]
        };

        var vm = AppPoolChecksViewModel.FromAppPoolChecksConfig(original);
        // The old view posts only the names.
        vm.Pools = new List<AppPoolOverrideRowViewModel>();
        vm.ManualPools = ["PoolA"];

        var config = vm.ToAppPoolChecksConfig(original);

        config.Pools.Should().ContainSingle();
        config.Pools[0].Name.Should().Be("PoolA");
        config.Pools[0].MemoryWarningMB.Should().Be(800);
        config.Pools[0].MemoryCriticalMB.Should().Be(1600);
        config.Pools[0].UptimeWarningHours.Should().Be(12);
        config.Pools[0].DisplayName.Should().Be("Pool A");
    }

    // ── Validation ───────────────────────────────────────────────────────────

    [Fact]
    public void ValidateThresholds_ValidValues_NoErrors()
    {
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "PoolA", MemoryWarningMB = 1000, MemoryCriticalMB = 2000, UptimeWarningHours = 24 }
        };

        var errors = AppPoolChecksViewModel.ValidateThresholds(rows, new AppPoolDefaults());

        errors.Should().BeEmpty();
    }

    [Fact]
    public void ValidateThresholds_ZeroValue_IsRejected()
    {
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "PoolA", MemoryWarningMB = 0 }
        };

        var errors = AppPoolChecksViewModel.ValidateThresholds(rows, new AppPoolDefaults());

        errors.Should().ContainSingle();
        errors[0].Field.Should().Be("MemoryWarningMB");
        errors[0].Message.Should().Contain("größer als 0");
    }

    [Fact]
    public void ValidateThresholds_NegativeValue_IsRejected()
    {
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "PoolA", UptimeWarningHours = -5 }
        };

        var errors = AppPoolChecksViewModel.ValidateThresholds(rows, new AppPoolDefaults());

        errors.Should().ContainSingle();
        errors[0].Field.Should().Be("UptimeWarningHours");
    }

    [Fact]
    public void ValidateThresholds_WarningNotBelowCritical_IsRejected()
    {
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "PoolA", MemoryWarningMB = 2000, MemoryCriticalMB = 1000 }
        };

        var errors = AppPoolChecksViewModel.ValidateThresholds(rows, new AppPoolDefaults());

        errors.Should().ContainSingle();
        errors[0].Field.Should().Be("MemoryWarningMB");
        errors[0].Message.Should().Contain("kleiner als die Kritischgrenze");
    }

    [Fact]
    public void ValidateThresholds_WarningEqualToCritical_IsRejected()
    {
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "PoolA", MemoryWarningMB = 1000, MemoryCriticalMB = 1000 }
        };

        AppPoolChecksViewModel.ValidateThresholds(rows, new AppPoolDefaults())
            .Should().ContainSingle();
    }

    [Fact]
    public void ValidateThresholds_OnlyWarning_CheckedAgainstGlobalCritical()
    {
        // Global: warning 500, critical 1000. A warning of 1000 is not below the global critical.
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "PoolA", MemoryWarningMB = 1200 }
        };

        var errors = AppPoolChecksViewModel.ValidateThresholds(rows, new AppPoolDefaults());

        errors.Should().ContainSingle();
        errors[0].Field.Should().Be("MemoryWarningMB");
        errors[0].Message.Should().Contain("1000");
    }

    [Fact]
    public void ValidateThresholds_OnlyWarning_BelowGlobalCritical_IsAccepted()
    {
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "PoolA", MemoryWarningMB = 800 }
        };

        AppPoolChecksViewModel.ValidateThresholds(rows, new AppPoolDefaults())
            .Should().BeEmpty();
    }

    [Fact]
    public void ValidateThresholds_OnlyCritical_CheckedAgainstGlobalWarning()
    {
        // Global: warning 500, critical 1000. A critical of 400 is not above the global warning.
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "PoolA", MemoryCriticalMB = 400 }
        };

        var errors = AppPoolChecksViewModel.ValidateThresholds(rows, new AppPoolDefaults());

        errors.Should().ContainSingle();
        errors[0].Field.Should().Be("MemoryCriticalMB");
        errors[0].Message.Should().Contain("500");
    }

    [Fact]
    public void ValidateThresholds_OnlyCritical_AboveGlobalWarning_IsAccepted()
    {
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "PoolA", MemoryCriticalMB = 2000 }
        };

        AppPoolChecksViewModel.ValidateThresholds(rows, new AppPoolDefaults())
            .Should().BeEmpty();
    }

    [Fact]
    public void ValidateThresholds_UsesTheGivenGlobalDefaults()
    {
        // Custom global defaults: warning 100, critical 200. A warning of 250 is not below the
        // global critical threshold of 200.
        var defaults = new AppPoolDefaults { MemoryWarningMB = 100, MemoryCriticalMB = 200 };
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "PoolA", MemoryWarningMB = 250 }
        };

        var errors = AppPoolChecksViewModel.ValidateThresholds(rows, defaults);

        errors.Should().ContainSingle();
        errors[0].Message.Should().Contain("200");
    }

    [Fact]
    public void ValidateThresholds_UsesTheGivenGlobalDefaults_ValidValue()
    {
        // Custom global defaults: warning 100, critical 200. A warning of 150 is fine.
        var defaults = new AppPoolDefaults { MemoryWarningMB = 100, MemoryCriticalMB = 200 };
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "PoolA", MemoryWarningMB = 150 }
        };

        AppPoolChecksViewModel.ValidateThresholds(rows, defaults).Should().BeEmpty();
    }

    [Fact]
    public void ValidateThresholds_EmptyName_IsIgnored()
    {
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "  ", MemoryWarningMB = 0 }
        };

        AppPoolChecksViewModel.ValidateThresholds(rows, new AppPoolDefaults())
            .Should().BeEmpty();
    }

    [Fact]
    public void ValidateThresholds_EmptyRows_NoErrors()
    {
        AppPoolChecksViewModel.ValidateThresholds(new List<AppPoolOverrideRowViewModel>(), new AppPoolDefaults())
            .Should().BeEmpty();
    }
}
