using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KeyBridge.Controls
{
    public partial class KeycapChain : UserControl
    {
        public static readonly DependencyProperty TokensProperty =
            DependencyProperty.Register(
                nameof(Tokens),
                typeof(IEnumerable<string>),
                typeof(KeycapChain),
                new PropertyMetadata(null, OnTokensChanged));

        public static readonly DependencyProperty IsAccentProperty =
            DependencyProperty.Register(
                nameof(IsAccent),
                typeof(bool),
                typeof(KeycapChain),
                new PropertyMetadata(false, OnTokensChanged));

        public static readonly DependencyProperty PlaceholderProperty =
            DependencyProperty.Register(
                nameof(Placeholder),
                typeof(string),
                typeof(KeycapChain),
                new PropertyMetadata("未设置", OnTokensChanged));

        public IEnumerable<string> Tokens
        {
            get => (IEnumerable<string>)GetValue(TokensProperty);
            set => SetValue(TokensProperty, value);
        }

        public bool IsAccent
        {
            get => (bool)GetValue(IsAccentProperty);
            set => SetValue(IsAccentProperty, value);
        }

        public string Placeholder
        {
            get => (string)GetValue(PlaceholderProperty);
            set => SetValue(PlaceholderProperty, value);
        }

        public KeycapChain()
        {
            InitializeComponent();
            Rebuild();
        }

        private static void OnTokensChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ((KeycapChain)d).Rebuild();
        }

        private void Rebuild()
        {
            KeyPanel.Children.Clear();

            var list = new List<string>();
            if (Tokens != null)
            {
                foreach (var t in Tokens)
                {
                    if (!string.IsNullOrWhiteSpace(t)) list.Add(t);
                }
            }

            if (list.Count == 0)
            {
                var emptyText = new TextBlock
                {
                    Text = Placeholder,
                    FontSize = 12.5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                emptyText.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                KeyPanel.Children.Add(emptyText);
                return;
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0)
                {
                    var plus = new TextBlock
                    {
                        Text = "+",
                        FontSize = 12,
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(5, 0, 5, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    plus.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
                    KeyPanel.Children.Add(plus);
                }

                var capBorder = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(1, 1, 1, 2.5),
                    Padding = new Thickness(9, 4, 9, 4),
                    MinWidth = 28,
                    VerticalAlignment = VerticalAlignment.Center
                };
                capBorder.SetResourceReference(Border.BackgroundProperty, IsAccent ? "KeycapAccentBgBrush" : "KeycapBgBrush");
                capBorder.SetResourceReference(Border.BorderBrushProperty, IsAccent ? "KeycapAccentBorderBrush" : "KeycapBorderBrush");

                var capText = new TextBlock
                {
                    Text = list[i],
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                capText.SetResourceReference(TextBlock.ForegroundProperty, IsAccent ? "KeycapAccentTextBrush" : "KeycapTextBrush");

                capBorder.Child = capText;
                KeyPanel.Children.Add(capBorder);
            }
        }
    }
}
