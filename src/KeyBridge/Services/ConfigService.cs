using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using KeyBridge.Models;
using KeyBridge.Native;

namespace KeyBridge.Services
{
    public class ConfigService
    {
        private const string ConfigFileName = "KeyBridge.config.json";

        public string ConfigFilePath { get; }
        public bool IsPortableMode { get; }

        public string LoadWarning { get; private set; }
        private string BackupPath => ConfigFilePath + ".bak";
        private string _preserveOriginalAt;

        internal ConfigService(string configPath)
        {
            ConfigFilePath = Path.GetFullPath(configPath);
            IsPortableMode = true;
        }

        public ConfigService()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string portablePath = Path.Combine(exeDir, ConfigFileName);
            string appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "KeyBridge");
            string appDataPath = Path.Combine(appDataDir, ConfigFileName);

            bool inProgramFiles = IsUnderDirectory(exeDir, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) ||
                                  IsUnderDirectory(exeDir, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));

            if (!inProgramFiles && CanWriteToDirectory(exeDir))
            {
                ConfigFilePath = portablePath;
                IsPortableMode = true;
            }
            else
            {
                ConfigFilePath = appDataPath;
                IsPortableMode = false;
            }
        }

        public AppSettings Load()
        {
            LoadWarning = null;
            _preserveOriginalAt = null;
            bool exists = File.Exists(ConfigFilePath);
            if (exists)
            {
                try
                {
                    var loaded = ReadFromFile(ConfigFilePath, allowOldConflict: true);
                    if (loaded.Rules.Any(r => r.Trigger.EqualsCombo(loaded.ToggleHotkey)))
                    {
                        // 1.0.1 allowed a toggle that shadowed a regular mapping.
                        // Keep all user rules and pause until the user has reviewed them.
                        var available = Enumerable.Range(0x41, 26).Select(vk =>
                            new KeyCombo(vk, ctrl: true, alt: true)).Prepend(
                                new KeyCombo(KeyCodeHelper.VK_P, ctrl: true, alt: true));
                        loaded.ToggleHotkey = available.FirstOrDefault(k =>
                            !loaded.Rules.Any(r => r.Trigger.EqualsCombo(k)))
                            ?? throw new InvalidDataException("无法找到空闲的暂停快捷键。");
                        loaded.GlobalEnabled = false;
                        LoadWarning = $"旧配置的暂停键与映射冲突，已暂停映射。暂用 {loaded.ToggleHotkey.DisplayText} 作为开关，请检查设置。";
                    }
                    return loaded;
                }
                catch (InvalidDataException)
                {
                    _preserveOriginalAt = ConfigFilePath + ".corrupt-" + Guid.NewGuid().ToString("N");
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // A sharing violation is not corruption. Never replace this file on startup.
                    _preserveOriginalAt = ConfigFilePath + ".unreadable-" + Guid.NewGuid().ToString("N");
                    LoadWarning = "配置暂时无法读取，映射已暂停。请检查文件权限后重启。";
                    return PausedDefaults();
                }
            }

            AppSettings settings = null;
            if (File.Exists(BackupPath))
            {
                try
                {
                    settings = ReadFromFile(BackupPath);
                    LoadWarning = "已从上一次备份恢复配置。";
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
                {
                    LoadWarning = "配置备份无法读取，映射已暂停。请检查配置或导入有效备份。";
                }
            }

            if (settings == null)
            {
                if (exists) LoadWarning = "配置格式无效，原文件已保留。映射已暂停，请检查配置或导入有效备份。";
                settings = LoadWarning == null ? AppSettings.CreateDefault() : PausedDefaults();
            }
            try
            {
                Save(settings);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                settings.GlobalEnabled = false;
                LoadWarning = "无法写入配置，映射已暂停。原文件未被删除，请检查保存目录。";
            }
            return settings;
        }

        private static AppSettings PausedDefaults()
        {
            var settings = AppSettings.CreateDefault();
            settings.GlobalEnabled = false;
            return settings;
        }

        public void Save(AppSettings settings)
        {
            Validate(settings);
            WriteToFile(ConfigFilePath, settings, _preserveOriginalAt ?? BackupPath);
            _preserveOriginalAt = null;
        }

        public void ExportToFile(string path, AppSettings settings)
        {
            if (string.Equals(Path.GetFullPath(path), ConfigFilePath, StringComparison.OrdinalIgnoreCase))
            {
                Save(settings);
                return;
            }
            Validate(settings);
            WriteToFile(path, settings, null);
        }

        public AppSettings ImportFromFile(string path) => ReadFromFile(path);

        private static AppSettings ReadFromFile(string path, bool allowOldConflict = false)
        {
            try
            {
                var bytes = File.ReadAllBytes(path);
                int start = bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf ? 3 : 0;
                // The framework reader may close a truncated outer object at EOF.
                int end = bytes.Length - 1;
                while (end >= start && (bytes[end] == ' ' || bytes[end] == '\t' ||
                    bytes[end] == '\r' || bytes[end] == '\n')) end--;
                if (end < start || bytes[end] != '}')
                    throw new InvalidDataException("配置文件不完整，请重新导出或选择有效的备份。");
                // The data-contract reader otherwise accepts some non-arrays as an empty list.
                var quotas = new XmlDictionaryReaderQuotas
                {
                    MaxDepth = 64,
                    MaxStringContentLength = 1024 * 1024,
                    MaxArrayLength = int.MaxValue
                };
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(bytes, start, bytes.Length - start, quotas))
                {
                    var document = new XmlDocument { XmlResolver = null };
                    document.Load(reader);
                    var rules = document.DocumentElement?["Rules"];
                    if (rules?.GetAttribute("type") != "array")
                        throw new InvalidDataException("请选择包含 Rules 数组的 KeyBridge 配置。");
                }
                using (var stream = new MemoryStream(bytes, start, bytes.Length - start))
                {
                    var serializer = new DataContractJsonSerializer(typeof(AppSettings));
                    var settings = serializer.ReadObject(stream) as AppSettings;
                    Validate(settings, allowOldConflict);
                    return settings;
                }
            }
            catch (Exception ex) when (ex is SerializationException || ex is XmlException ||
                ex is FormatException || ex is OverflowException || ex is ArgumentException)
            {
                throw new InvalidDataException("无法解析 KeyBridge 配置文件。", ex);
            }
        }

        internal static void Validate(AppSettings settings, bool allowOldConflict = false)
        {
            if (settings?.Rules == null || settings.ToggleHotkey?.IsValid != true)
                throw new InvalidDataException("配置缺少有效的规则列表或暂停快捷键。");
            settings.EnsureDefaults();
            if (settings.NumpadMode != NumpadModes.Always && settings.NumpadMode != NumpadModes.NumLockOn &&
                settings.NumpadMode != NumpadModes.NumLockOff)
                throw new InvalidDataException("小键盘模式无效。");
            if (settings.ThemeMode != ThemeModes.System && settings.ThemeMode != ThemeModes.Light &&
                settings.ThemeMode != ThemeModes.Dark)
                throw new InvalidDataException("界面主题无效。");

            var triggers = new HashSet<int>();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < settings.Rules.Count; i++)
            {
                var rule = settings.Rules[i];
                if (rule?.Trigger?.IsValid != true || rule.Target?.IsValid != true || rule.Trigger.EqualsCombo(rule.Target))
                    throw new InvalidDataException($"第 {i + 1} 条规则的触发键或目标键无效。");
                if (string.IsNullOrWhiteSpace(rule.Id)) rule.Id = Guid.NewGuid().ToString("N");
                if (!ids.Add(rule.Id) || !triggers.Add(rule.Trigger.TriggerId))
                    throw new InvalidDataException($"第 {i + 1} 条规则的标识或触发键重复。");
                if (!allowOldConflict && rule.Trigger.EqualsCombo(settings.ToggleHotkey))
                    throw new InvalidDataException($"第 {i + 1} 条规则与暂停快捷键 {settings.ToggleHotkey.DisplayText} 冲突。");
            }
        }

        private static void WriteToFile(string path, AppSettings settings, string backup)
        {
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, false, true, "  "))
                    {
                        new DataContractJsonSerializer(typeof(AppSettings)).WriteObject(writer, settings);
                        writer.Flush();
                    }
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, backup);
                else File.Move(temp, path);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static bool CanWriteToDirectory(string dir)
        {
            try
            {
                string probe = Path.Combine(dir, ".keybridge_write_test_" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsUnderDirectory(string path, string root)
        {
            if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root)) return false;
            string fullPath = Path.GetFullPath(path).TrimEnd('\\') + "\\";
            string fullRoot = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            return fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
        }
    }
}
