using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using TreesizeKeeper.Models;

namespace TreesizeKeeper.Dialogs
{
    public partial class ExclusionsWindow : Window
    {
        public ScanOptions ResultOptions { get; private set; }

        public ExclusionsWindow(ScanOptions options)
        {
            InitializeComponent();
            ScanOptions source = options ?? new ScanOptions();
            ChkHidden.IsChecked = source.IncludeHidden;
            ChkSystem.IsChecked = source.IncludeSystem;
            ChkReparse.IsChecked = source.FollowReparsePoints;
            TxtRules.Text = string.Join(Environment.NewLine, source.Exclusions ?? new List<string>());
            UpdateHint();
        }

        private void UpdateHint()
        {
            TxtRulesHint.Visibility = string.IsNullOrEmpty(TxtRules.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void TxtRules_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateHint();
        }

        private void InsertExamples_Click(object sender, RoutedEventArgs e)
        {
            string[] examples = { "node_modules", "*.tmp", "Windows\\WinSxS", "$RECYCLE.BIN" };
            var lines = new List<string>((TxtRules.Text ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            bool changed = false;
            foreach (string ex in examples)
            {
                if (!lines.Any(l => string.Equals(l.Trim(), ex, StringComparison.OrdinalIgnoreCase)))
                {
                    lines.Add(ex);
                    changed = true;
                }
            }
            if (changed)
            {
                TxtRules.Text = string.Join(Environment.NewLine, lines);
                TxtRules.CaretIndex = TxtRules.Text.Length;
            }
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            var rules = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string text = TxtRules.Text ?? string.Empty;
            foreach (string raw in text.Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string p = raw.Trim();
                if (p.Length == 0 || p.StartsWith("#", StringComparison.Ordinal)) continue;
                if (seen.Add(p)) rules.Add(p);
            }

            ResultOptions = new ScanOptions
            {
                IncludeHidden = ChkHidden.IsChecked == true,
                IncludeSystem = ChkSystem.IsChecked == true,
                FollowReparsePoints = ChkReparse.IsChecked == true,
                Exclusions = rules
            };
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
