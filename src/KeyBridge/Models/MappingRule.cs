using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;

namespace KeyBridge.Models
{
    [DataContract]
    public class MappingRule : INotifyPropertyChanged
    {
        private string _id = Guid.NewGuid().ToString("N");
        private string _name = string.Empty;
        private KeyCombo _trigger = new KeyCombo();
        private KeyCombo _target = new KeyCombo();
        private bool _enabled = true;

        [DataMember(Order = 1)]
        public string Id
        {
            get => _id;
            set { _id = string.IsNullOrWhiteSpace(value) ? Guid.NewGuid().ToString("N") : value; OnPropertyChanged(); }
        }

        [DataMember(Order = 2)]
        public string Name
        {
            get => _name;
            set { _name = value ?? string.Empty; OnPropertyChanged(); }
        }

        [DataMember(Order = 3)]
        public KeyCombo Trigger
        {
            get => _trigger;
            set
            {
                _trigger = value ?? new KeyCombo();
                OnPropertyChanged();
                OnPropertyChanged(nameof(TriggerTokens));
                OnPropertyChanged(nameof(TriggerDisplay));
            }
        }

        [DataMember(Order = 4)]
        public KeyCombo Target
        {
            get => _target;
            set
            {
                _target = value ?? new KeyCombo();
                OnPropertyChanged();
                OnPropertyChanged(nameof(TargetTokens));
                OnPropertyChanged(nameof(TargetDisplay));
            }
        }

        [DataMember(Order = 5)]
        public bool Enabled
        {
            get => _enabled;
            set { if (_enabled != value) { _enabled = value; OnPropertyChanged(); } }
        }

        public List<string> TriggerTokens => Trigger?.GetDisplayTokens() ?? new List<string>();
        public List<string> TargetTokens => Target?.GetDisplayTokens() ?? new List<string>();
        public string TriggerDisplay => Trigger?.DisplayText ?? "未设置";
        public string TargetDisplay => Target?.DisplayText ?? "未设置";

        public void RefreshDisplay()
        {
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(Trigger));
            OnPropertyChanged(nameof(Target));
            OnPropertyChanged(nameof(TriggerTokens));
            OnPropertyChanged(nameof(TargetTokens));
            OnPropertyChanged(nameof(TriggerDisplay));
            OnPropertyChanged(nameof(TargetDisplay));
            OnPropertyChanged(nameof(Enabled));
        }

        public MappingRule Clone()
        {
            return new MappingRule
            {
                Id = Id,
                Name = Name,
                Trigger = Trigger?.Clone() ?? new KeyCombo(),
                Target = Target?.Clone() ?? new KeyCombo(),
                Enabled = Enabled
            };
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
