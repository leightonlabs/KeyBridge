using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using KeyBridge.Models;
using KeyBridge.Services;
using static KeyBridge.Native.KeyCodeHelper;

namespace KeyBridge.Tests
{
    internal static partial class Program
    {
        private static void Invalid(Action action, string name)
        {
            try { action(); }
            catch (InvalidDataException) { Check(true, name); return; }
            throw new Exception("Invalid data accepted: " + name);
        }

        private static void WriteFixture(string path, AppSettings settings)
        {
            using (var file = File.Create(path))
                new DataContractJsonSerializer(typeof(AppSettings)).WriteObject(file, settings);
        }

        private static void CheckConfig()
        {
            string path = Path.Combine(_dir, "settings.json");
            string backup = path + ".bak";
            string external = Path.Combine(_dir, "import.json");
            var config = new ConfigService(path);
            var defaults = config.Load();
            Check(defaults.GlobalEnabled && defaults.Rules.Count == 4 && defaults.Rules.Count(r => r.Enabled) == 3 &&
                defaults.ToggleHotkey.EqualsCombo(new KeyCombo(VK_P, ctrl: true, alt: true)), "original defaults");
            string original = File.ReadAllText(path);
            foreach (var bad in new[] {
                "{}", "{\"other\":123}", "[]", "null", "{\"Rules\":null}", "{\"Rules\":[null]}",
                "{\"Rules\":{}}", "{\"Rules\":[{}]}", "{\"Rules\":[],\"ToggleHotkey\":null}",
                "{\"Rules\":[],\"NumpadMode\":\"oops\"}", "{\"Rules\":[],\"ThemeMode\":\"oops\"}",
                "{\"Rules\":[", "{\"Rules\":[]", "{\"Rules\":[]} garbage", ""
            })
            {
                File.WriteAllText(external, bad);
                Invalid(() => config.ImportFromFile(external), bad);
            }
            Check(original == File.ReadAllText(path), "bad imports leave file intact");
            File.WriteAllText(external, "{\"Rules\":[]}", new UTF8Encoding(true));
            Check(config.ImportFromFile(external).Rules.Count == 0, "explicit empty rules, UTF-8 BOM");
            var next = config.Load();
            Check(config.LoadWarning == null, "read normal profile");
            next.Rules[0].Name = "改名 & <复制>";
            next.Rules[0].Target = new KeyCombo(VK_S, ctrl: true);
            next.Rules[0].Enabled = false;
            next.NumpadMode = NumpadModes.NumLockOff;
            next.ThemeMode = ThemeModes.Dark;
            config.Save(next);
            Check(File.ReadAllText(backup) == original, "backup exact prior bytes");
            config.ExportToFile(external, next);
            var back = config.ImportFromFile(external);
            Check(back.Rules[0].Name == next.Rules[0].Name && !back.Rules[0].Enabled &&
                back.Rules[0].Id == next.Rules[0].Id && back.Rules[0].Target.EqualsCombo(next.Rules[0].Target) &&
                back.NumpadMode == next.NumpadMode && back.ThemeMode == next.ThemeMode, "export round trip");
            string good = File.ReadAllText(path);
            var conflict = next.WithMappings(next);
            conflict.ToggleHotkey = conflict.Rules[0].Trigger;
            WriteFixture(external, conflict);
            Invalid(() => config.ImportFromFile(external), "toggle conflict");
            Invalid(() => config.Save(conflict), "save conflict");
            conflict.ToggleHotkey = next.ToggleHotkey;
            conflict.Rules[0].Id = conflict.Rules[1].Id;
            Invalid(() => config.Save(conflict), "duplicate id");
            conflict = next.WithMappings(next);
            conflict.Rules[0].Trigger = conflict.Rules[1].Trigger.Clone();
            conflict.Rules[0].Trigger.IsExtended = true;
            Invalid(() => config.Save(conflict), "duplicate trigger despite irrelevant extension");
            conflict.Rules[0].Trigger = new KeyCombo(0x10041);
            Invalid(() => config.Save(conflict), "out-of-range trigger");
            conflict.Rules[0].Trigger = new KeyCombo(VK_LCONTROL);
            Invalid(() => config.Save(conflict), "modifier-only trigger");
            conflict.Rules[0].Trigger = conflict.Rules[0].Target.Clone();
            Invalid(() => config.Save(conflict), "identity mapping");
            Check(good == File.ReadAllText(path), "failed validation before mutation");
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try { config.Save(defaults); throw new Exception("write should fail on locked file"); }
                catch (IOException) { Check(true, "sharing violation"); }
                var locked = new ConfigService(path);
                Check(!locked.Load().GlobalEnabled && locked.LoadWarning != null, "loading locked file pauses safely");
            }
            Check(good == File.ReadAllText(path) && !Directory.GetFiles(_dir, "*.tmp").Any(), "write failure preserves original, no tmp");
            config.Save(next);
            Check(good == File.ReadAllText(backup), "subsequent backup rotation");
            const string broken = "{\"Rules\":[{\"Name\":\"cut";
            File.WriteAllText(path, broken);
            var recovered = config.Load();
            Check(config.LoadWarning != null && recovered.Rules[0].Name == next.Rules[0].Name &&
                File.ReadAllText(backup) == good, "corrupt profile restores good backup");
            Check(Directory.GetFiles(_dir, "*.corrupt-*").Select(File.ReadAllText).Contains(broken), "preserve damaged original");
            Check(config.Load().Rules[0].Name == next.Rules[0].Name && config.LoadWarning == null, "recovered profile on disk");
            File.Delete(path);
            Check(config.Load().Rules[0].Name == next.Rules[0].Name && config.LoadWarning != null, "missing profile restores backup");
            File.Delete(backup);
            File.WriteAllText(path, broken);
            Check(!config.Load().GlobalEnabled && config.LoadWarning != null, "no backup -> paused");
            Check(!config.Load().GlobalEnabled && config.LoadWarning == null, "paused settings persist");
            File.WriteAllText(path, "{}");
            File.WriteAllText(backup, "null");
            Check(!config.Load().GlobalEnabled && File.ReadAllText(backup) == "null", "both files damaged");
            next.ToggleHotkey = next.Rules[1].Trigger.Clone();
            WriteFixture(path, next);
            string prior = File.ReadAllText(path);
            var repaired = config.Load();
            Check(!repaired.GlobalEnabled && repaired.Rules.Count == 4 && config.LoadWarning != null &&
                !repaired.Rules.Any(x => x.Trigger.EqualsCombo(repaired.ToggleHotkey)) && File.ReadAllText(path) == prior,
                "old hotkey conflict preserves original and rules");

            next.ToggleHotkey = defaults.ToggleHotkey;
            var staged = RuleChanges.ApplyPresets(next, defaults.Rules.Take(3), out var changes);
            Check(changes.Count == 1 && staged.Rules[0].Enabled && staged.Rules[0].Target.KeyCode == VK_C, "preview and accept template");
            Check(!next.Rules[0].Enabled && next.Rules[0].Target.KeyCode == VK_S, "cancel is mutation free");
            var empty = new AppSettings { ToggleHotkey = defaults.Rules[1].Trigger };
            Invalid(() => RuleChanges.ApplyPresets(empty, defaults.Rules, out _), "template reserved trigger");
            Check(empty.Rules.Count == 0, "no partial edits");
            var valid = new AppSettings { Rules = { Rule(VK_RETURN), Rule(VK_RETURN, extended: true) } };
            ConfigService.Validate(valid);
            Check(valid.Rules.Count == 2, "two Enter triggers accepted");
        }
    }
}
