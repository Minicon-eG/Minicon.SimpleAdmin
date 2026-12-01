using System.Text.Json;
using FluentAssertions;
using Minicon.SimpleAdmin.Models.Config;
using Minicon.SimpleAdmin.WebUI.Services;
using Minicon.SimpleAdmin.WebUI.ViewModels;

namespace Minicon.SimpleAdmin.Tests.Services;

/// <summary>
/// P8 – Nachbesserung (Review Grok + Browsertest):
/// <list type="bullet">
/// <item>Kein Erben fremder Felder: eine Zeile übernimmt weder den Anzeigenamen noch die
/// unbekannten Felder eines anderen Eintrags; die unbekannten Felder kommen ausschließlich aus
/// dem versteckten <c>UnknownFieldsJson</c> der Zeile.</item>
/// <item>Der Speicherweg (UpdateServer) darf die unbekannten Felder nicht positionsweise
/// vererben – der AppPool wird über seinen Namen identifiziert.</item>
/// <item><c>ValidateThresholds</c> liefert den Zeilenindex (auch bei doppeltem Namen).</item>
/// <item>Die globalen Grenzen (<c>features.appPools.defaults</c>) werden geprüft.</item>
/// </list>
/// </summary>
public sealed class AppPoolNachbesserungTests : IDisposable
{
    private readonly string _tempDirectory =
        Path.Combine(Path.GetTempPath(), "simpleadmin-tests", "p8-nachbesserung-" + Guid.NewGuid().ToString("N"));

    public AppPoolNachbesserungTests() => Directory.CreateDirectory(_tempDirectory);

    public void Dispose()
    {
        try { Directory.Delete(_tempDirectory, recursive: true); } catch { /* temp */ }
    }

    // ── Befund 2: kein Erben fremder Felder ─────────────────────────────────

    [Fact]
    public void ToAppPoolConfig_UsesOnlyThePostedValuesOfTheRow()
    {
        // Der Anzeigename kommt aus dem versteckten Feld der Zeile selbst.
        var row = new AppPoolOverrideRowViewModel
        {
            Name = "PoolA",
            DisplayName = "Anzeige A",
            Enabled = false,
            MemoryWarningMB = 1000
        };

        var config = row.ToAppPoolConfig();

        config.Name.Should().Be("PoolA");
        config.DisplayName.Should().Be("Anzeige A");
        config.Enabled.Should().BeFalse();
        config.MemoryWarningMB.Should().Be(1000);
    }

    [Fact]
    public void ToAppPoolConfig_DoesNotInheritTheDisplayNameOfAnotherPool()
    {
        // Umbenennen von Pool A auf den Namen von Pool B darf nicht B's Anzeigenamen ziehen.
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools =
            [
                new AppPoolConfig { Name = "PoolA", DisplayName = "Anzeige A", Enabled = true },
                new AppPoolConfig { Name = "PoolB", DisplayName = "Anzeige B", Enabled = true }
            ]
        };

        var vm = AppPoolChecksViewModel.FromAppPoolChecksConfig(original);
        // Pool A wird in Pool B umbenannt – die Zeile bringt ihren eigenen (leeren) Anzeigenamen mit.
        vm.Pools[0].Name = "PoolB";
        vm.Pools[0].DisplayName = null;

        var config = vm.ToAppPoolChecksConfig(original);

        config.Pools.Should().HaveCount(2);
        config.Pools[0].DisplayName.Should().BeNull("eine Zeile erbt nichts von einem anderen Eintrag");
    }

    [Fact]
    public void ToAppPoolConfig_DoesNotInheritTheUnknownFieldsOfAnotherPool()
    {
        // Pool A hat keine unbekannten Felder, Pool B schon. Wird A auf B umbenannt, darf A
        // nicht B's Zusatzfelder bekommen.
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools =
            [
                new AppPoolConfig { Name = "PoolA", Enabled = true },
                new AppPoolConfig { Name = "PoolB", Enabled = true }
            ]
        };
        original.Pools[1].ExtensionData["customField"] =
            JsonDocument.Parse("\"keep-me\"").RootElement.Clone();

        var vm = AppPoolChecksViewModel.FromAppPoolChecksConfig(original);
        vm.Pools[0].Name = "PoolB";
        // Das versteckte Feld der Zeile A ist leer.
        vm.Pools[0].UnknownFieldsJson = null;

        var config = vm.ToAppPoolChecksConfig(original);

        config.Pools.Should().HaveCount(2);
        config.Pools[0].ExtensionData.Should().NotContainKey("customField");
        config.Pools[1].ExtensionData.Should().ContainKey("customField");
    }

    [Fact]
    public void ToAppPoolConfig_UnknownFieldsComeOnlyFromThePostedJson()
    {
        var row = new AppPoolOverrideRowViewModel
        {
            Name = "PoolA",
            UnknownFieldsJson = """{"customField":"keep-me"}"""
        };

        var config = row.ToAppPoolConfig();

        config.ExtensionData.Should().ContainKey("customField");
        config.ExtensionData["customField"].GetString().Should().Be("keep-me");
    }

    [Fact]
    public void ToAppPoolConfig_DiscardsKnownPropertyNamesFromTheUnknownFields()
    {
        // Bekannte Eigenschaften gehören den normalen Feldern – als Zusatzfeld würden sie beim
        // Serialisieren kollidieren.
        var row = new AppPoolOverrideRowViewModel
        {
            Name = "PoolA",
            UnknownFieldsJson =
                """{"name":"X","displayName":"Y","enabled":false,"memoryWarningMB":1,"memoryCriticalMB":2,"uptimeWarningHours":3,"customField":"keep-me"}"""
        };

        var config = row.ToAppPoolConfig();

        config.ExtensionData.Should().ContainKey("customField");
        config.ExtensionData.Should().NotContainKey("name");
        config.ExtensionData.Should().NotContainKey("displayName");
        config.ExtensionData.Should().NotContainKey("enabled");
        config.ExtensionData.Should().NotContainKey("memoryWarningMB");
        config.ExtensionData.Should().NotContainKey("memoryCriticalMB");
        config.ExtensionData.Should().NotContainKey("uptimeWarningHours");
    }

    [Fact]
    public void PreserveUnknownFields_AppPoolsAreMatchedByName()
    {
        // Zwei Pools mit unterschiedlichen Zusatzfeldern. Wird einer gelöscht und ein neuer
        // angelegt (gleiche Listenlänge), darf der verbleibende Pool nicht die Schlüssel des
        // gelöschten übernehmen.
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools =
            [
                new AppPoolConfig { Name = "PoolA", Enabled = true },
                new AppPoolConfig { Name = "PoolB", Enabled = true }
            ]
        };
        original.Pools[0].ExtensionData["fieldA"] = JsonDocument.Parse("1").RootElement.Clone();
        original.Pools[1].ExtensionData["fieldB"] = JsonDocument.Parse("2").RootElement.Clone();

        var replacement = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools =
            [
                new AppPoolConfig { Name = "PoolA", Enabled = true },
                new AppPoolConfig { Name = "PoolC", Enabled = true }
            ]
        };

        ConfigurationService.PreserveUnknownFields(replacement, original);

        replacement.Pools[0].ExtensionData.Should().ContainKey("fieldA");
        replacement.Pools[0].ExtensionData.Should().NotContainKey("fieldB");
        replacement.Pools[1].ExtensionData.Should().NotContainKey("fieldA");
        replacement.Pools[1].ExtensionData.Should().NotContainKey("fieldB",
            "ein neuer Eintrag darf kein Feld erben");
    }

    [Fact]
    public void PreserveUnknownFields_AppPoolsAreMatchedByNameCaseInsensitive()
    {
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools = [new AppPoolConfig { Name = "PoolA", Enabled = true }]
        };
        original.Pools[0].ExtensionData["fieldA"] = JsonDocument.Parse("1").RootElement.Clone();

        var replacement = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools = [new AppPoolConfig { Name = "poola", Enabled = true }]
        };

        ConfigurationService.PreserveUnknownFields(replacement, original);

        replacement.Pools[0].ExtensionData.Should().ContainKey("fieldA");
    }

    [Fact]
    public void PreserveUnknownFields_AmbiguousAppPoolNames_InheritNothing()
    {
        // Zwei Einträge mit demselben Namen: der Schlüssel ist mehrdeutig – es wird nichts geerbt.
        var original = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools =
            [
                new AppPoolConfig { Name = "PoolA", Enabled = true },
                new AppPoolConfig { Name = "PoolA", Enabled = true }
            ]
        };
        original.Pools[0].ExtensionData["fieldA"] = JsonDocument.Parse("1").RootElement.Clone();

        var replacement = new AppPoolChecksConfig
        {
            Enabled = true,
            DiscoverAll = false,
            Pools =
            [
                new AppPoolConfig { Name = "PoolA", Enabled = true },
                new AppPoolConfig { Name = "PoolA", Enabled = true }
            ]
        };

        ConfigurationService.PreserveUnknownFields(replacement, original);

        replacement.Pools[0].ExtensionData.Should().NotContainKey("fieldA");
        replacement.Pools[1].ExtensionData.Should().NotContainKey("fieldA");
    }

    // ── Befund 2: der echte Speicherweg ─────────────────────────────────────

    [Fact]
    public async Task RealStoragePath_DeletedPoolAndNewPool_NoForeignUnknownFields()
    {
        // Der Test läuft über den echten Speicherpfad des WebUI:
        // config.json → ServerViewModel (Formular) → ToServer(originalChecks) →
        // ConfigurationService.UpdateServer → SaveToFileAsync.
        const string json = """
            {
              "servers": [
                {
                  "name": "srv01",
                  "active": true,
                  "checks": {
                    "appPools": {
                      "enabled": true,
                      "discoverAll": false,
                      "pools": [
                        {
                          "name": "PoolA",
                          "enabled": true,
                          "memoryWarningMB": 800,
                          "futureFieldA": "A"
                        },
                        {
                          "name": "PoolB",
                          "enabled": true,
                          "memoryWarningMB": 900,
                          "futureFieldB": "B"
                        }
                      ]
                    }
                  }
                }
              ]
            }
            """;

        var configPath = Path.Combine(_tempDirectory, "config.json");
        File.WriteAllText(configPath, json);

        var service = new ConfigurationService(
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        service.LoadFromFile(json, configPath);

        var server = service.GetServer("srv01");
        server.Should().NotBeNull();
        server!.Checks!.AppPools.Should().NotBeNull();
        server.Checks!.AppPools!.Pools.Should().HaveCount(2);

        // Das Formular wird geladen, PoolB wird gelöscht und PoolC angelegt (gleiche Länge).
        var viewModel = ServerViewModel.FromServer(server);
        var appPools = viewModel.Checks!.AppPools!;
        appPools.Pools.Should().HaveCount(2);

        // PoolB entfernen …
        appPools.Pools.RemoveAt(1);
        // … und PoolC anlegen (die Zeile trägt keine unbekannten Felder).
        appPools.Pools.Add(new AppPoolOverrideRowViewModel
        {
            Name = "PoolC",
            Enabled = true,
            MemoryWarningMB = 1000
        });
        appPools.PoolsPosted = true;

        // Das Formular wird zurückgeschrieben — der echte Speicherpfad.
        var originalChecks = service.GetServer("srv01")?.Checks;
        var updated = viewModel.ToServer(originalChecks);
        service.UpdateServer("srv01", updated);
        await service.SaveToFileAsync();

        using var saved = JsonDocument.Parse(File.ReadAllText(configPath));
        var pools = saved.RootElement
            .GetProperty("servers")[0]
            .GetProperty("checks")
            .GetProperty("appPools")
            .GetProperty("pools");

        pools.GetArrayLength().Should().Be(2);
        var poolA = pools.EnumerateArray().First(p => p.GetProperty("name").GetString() == "PoolA");
        var poolC = pools.EnumerateArray().First(p => p.GetProperty("name").GetString() == "PoolC");

        poolA.TryGetProperty("futureFieldA", out _).Should().BeTrue(
            "PoolA behält sein eigenes unbekanntes Feld");
        poolA.TryGetProperty("futureFieldB", out _).Should().BeFalse(
            "PoolA darf nicht die Felder von PoolB erben");
        poolC.TryGetProperty("futureFieldA", out _).Should().BeFalse(
            "der neue Pool darf kein fremdes Feld erben");
        poolC.TryGetProperty("futureFieldB", out _).Should().BeFalse(
            "der neue Pool darf kein fremdes Feld erben");
    }

    // ── Befund 5: ValidateThresholds liefert den Zeilenindex ────────────────

    [Fact]
    public void ValidateThresholds_ReturnsTheRowIndexOfTheOffendingRow()
    {
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "PoolA", MemoryWarningMB = 800 },
            new() { Name = "PoolB", MemoryWarningMB = 0 }
        };

        var errors = AppPoolChecksViewModel.ValidateThresholds(rows, new AppPoolDefaults());

        errors.Should().ContainSingle();
        errors[0].RowIndex.Should().Be(1);
    }

    [Fact]
    public void ValidateThresholds_WithDuplicatedNames_ReportsTheCorrectRow()
    {
        // Zwei Zeilen heißen gleich – die Meldung muss an der zweiten Zeile hängen,
        // nicht an der ersten.
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "PoolA", MemoryWarningMB = 1000, MemoryCriticalMB = 2000 },
            new() { Name = "PoolA", MemoryWarningMB = 5000, MemoryCriticalMB = 1000 }
        };

        var errors = AppPoolChecksViewModel.ValidateThresholds(rows, new AppPoolDefaults());

        errors.Should().ContainSingle();
        errors[0].RowIndex.Should().Be(1);
        errors[0].Field.Should().Be("MemoryWarningMB");
    }

    [Fact]
    public void ValidateThresholds_KeepsTheIndexOfRowsWithAnEmptyName()
    {
        // Eine Zeile ohne Namen wird übersprungen, aber sie zählt in der Indexierung –
        // die Meldung hängt an der Zeile mit dem Fehler.
        var rows = new List<AppPoolOverrideRowViewModel>
        {
            new() { Name = "   ", MemoryWarningMB = 0 },
            new() { Name = "PoolB", MemoryWarningMB = 0 }
        };

        var errors = AppPoolChecksViewModel.ValidateThresholds(rows, new AppPoolDefaults());

        errors.Should().ContainSingle();
        errors[0].RowIndex.Should().Be(1);
    }

    // ── Befund 4: die globalen Grenzen werden geprüft ───────────────────────

    [Fact]
    public void AppPoolDefaultsValidator_ValidValues_NoErrors()
    {
        var defaults = new AppPoolDefaults { MemoryWarningMB = 500, MemoryCriticalMB = 1000 };

        AppPoolDefaultsValidator.Validate(defaults).Should().BeEmpty();
    }

    [Fact]
    public void AppPoolDefaultsValidator_WarningNotBelowCritical_IsRejected()
    {
        var defaults = new AppPoolDefaults { MemoryWarningMB = 1000, MemoryCriticalMB = 1000 };

        var errors = AppPoolDefaultsValidator.Validate(defaults);

        errors.Should().ContainSingle();
        errors[0].Field.Should().Be("MemoryWarningMB");
        errors[0].Message.Should().Contain("kleiner als");
    }

    [Fact]
    public void AppPoolDefaultsValidator_ZeroValue_IsRejected()
    {
        var defaults = new AppPoolDefaults { MemoryWarningMB = 0, MemoryCriticalMB = 1000 };

        var errors = AppPoolDefaultsValidator.Validate(defaults);

        errors.Should().ContainSingle();
        errors[0].Field.Should().Be("MemoryWarningMB");
        errors[0].Message.Should().Contain("größer als 0");
    }

    [Fact]
    public void AppPoolDefaultsValidator_Null_IsNoError()
    {
        AppPoolDefaultsValidator.Validate(null).Should().BeEmpty();
    }

    [Fact]
    public void AppPoolDefaultsValidator_UptimeZero_IsAllowed()
    {
        // 0 = deaktiviert (dokumentierte Bedeutung der globalen Uptime-Warnung).
        var defaults = new AppPoolDefaults
        {
            MemoryWarningMB = 500,
            MemoryCriticalMB = 1000,
            UptimeWarningHours = 0
        };

        AppPoolDefaultsValidator.Validate(defaults).Should().BeEmpty();
    }
}
