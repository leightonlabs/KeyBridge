using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using KeyBridge.Models;

namespace KeyBridge.Services
{
    public class ConfigService
    {
        private const string ConfigFileName = "KeyBridge.config.json";

        public string ConfigFilePath { get; }
        public bool IsPortableMode { get; }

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
            try
            {
                if (File.Exists(ConfigFilePath))
                {
                    var loaded = ReadFromFile(ConfigFilePath);
                    if (loaded != null)
                    {
                        loaded.EnsureDefaults();
                        return loaded;
                    }
                }
            }
            catch
            {
                // Fall back to default settings if config is corrupted
            }

            var defaults = AppSettings.CreateDefault();
            Save(defaults);
            return defaults;
        }

        public void Save(AppSettings settings)
        {
            if (settings == null) return;
            WriteToFile(ConfigFilePath, settings);
        }

        public void ExportToFile(string path, AppSettings settings)
        {
            WriteToFile(path, settings);
        }

        public AppSettings ImportFromFile(string path)
        {
            var imported = ReadFromFile(path);
            if (imported == null)
            {
                throw new InvalidDataException("配置文件格式无效。");
            }
            imported.EnsureDefaults();
            return imported;
        }

        private static AppSettings ReadFromFile(string path)
        {
            var serializer = new DataContractJsonSerializer(typeof(AppSettings));
            using (var fs = File.OpenRead(path))
            {
                return serializer.ReadObject(fs) as AppSettings;
            }
        }

        private static void WriteToFile(string path, AppSettings settings)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var serializer = new DataContractJsonSerializer(typeof(AppSettings));
            using (var ms = new MemoryStream())
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, ownsStream: false, indent: true, indentChars: "  "))
                {
                    serializer.WriteObject(writer, settings);
                    writer.Flush();
                }

                string tempPath = path + ".tmp";
                File.WriteAllBytes(tempPath, ms.ToArray());
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                File.Move(tempPath, path);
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
