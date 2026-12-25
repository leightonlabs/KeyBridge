using System.Collections.Generic;
using System.IO;
using System.Linq;
using KeyBridge.Models;

namespace KeyBridge.Services
{
    internal static class RuleChanges
    {
        // Stage the entire template before showing a confirmation or changing live rules.
        internal static AppSettings ApplyPresets(AppSettings settings, IEnumerable<MappingRule> presets,
            out List<string> replacements)
        {
            var next = settings.WithMappings(settings);
            replacements = new List<string>();
            foreach (var preset in presets)
            {
                if (preset.Trigger.EqualsCombo(next.ToggleHotkey))
                    throw new InvalidDataException($"「{preset.TriggerDisplay}」已用作全局暂停快捷键，请先修改暂停键。");

                var existing = next.Rules.FirstOrDefault(r => r.Trigger.EqualsCombo(preset.Trigger));
                if (existing == null)
                {
                    next.Rules.Add(preset.Clone());
                    continue;
                }
                if (existing.Target.EqualsCombo(preset.Target) &&
                    existing.Name == preset.Name && existing.Enabled) continue;
                replacements.Add($"{existing.TriggerDisplay}　{existing.Name}（{existing.TargetDisplay}）→ {preset.TargetDisplay}");
                existing.Enabled = true;
                existing.Target = preset.Target.Clone();
                existing.Name = preset.Name;
            }
            return next;
        }
    }
}
