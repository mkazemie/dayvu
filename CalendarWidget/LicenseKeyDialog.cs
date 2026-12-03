// Dayvu
// Copyright (C) 2026 Mahdi Kazemiesfahani
// SPDX-License-Identifier: PolyForm-Shield-1.0.0

namespace CalendarWidget;

/// <summary>Asks for the licence key from the purchase email. Sizes itself from its contents, so it fits any display scale.</summary>
internal static class LicenseKeyDialog
{
    /// <summary>The key as typed (trimmed), or null when the user cancelled or left it empty.</summary>
    public static string? Ask(IWin32Window owner)
    {
        using var form = new Form
        {
            Text = "Dayvu licence key",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            TopMost = true,  // Settings is topmost too: stay above it
            StartPosition = FormStartPosition.CenterParent,
            AutoScaleMode = AutoScaleMode.Dpi,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(14),
        };
        var label = new Label { Text = "Paste the key from the email you got after buying:", AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
        var box = new TextBox { Width = 380, MaxLength = 128, Margin = new Padding(0, 0, 0, 14), AccessibleName = "Licence key" };
        var ok = new Button { Text = "Use this key", AutoSize = true, DialogResult = DialogResult.OK, Padding = new Padding(8, 2, 8, 2) };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel, Padding = new Padding(8, 2, 8, 2) };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        buttons.Controls.AddRange([cancel, ok]);
        var rows = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        rows.Controls.AddRange([label, box, buttons]);
        form.Controls.Add(rows);
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        if (form.ShowDialog(owner) != DialogResult.OK)
            return null;
        string key = box.Text.Trim();
        return key.Length == 0 ? null : key;
    }
}
