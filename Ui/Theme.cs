using System;
using System.Drawing;
using System.Windows.Forms;

namespace PharmacyUi
{
    internal static class Theme
    {
        public static readonly Color Teal = Color.FromArgb(15, 118, 110);
        public static readonly Color Deep = Color.FromArgb(16, 45, 45);
        public static readonly Color Mint = Color.FromArgb(153, 246, 228);
        public static readonly Color Paper = Color.FromArgb(244, 247, 248);
        public static readonly Color Ink = Color.FromArgb(17, 36, 44);
        public static readonly Color Muted = Color.FromArgb(74, 92, 102);
        public static readonly Color Line = Color.FromArgb(218, 229, 232);
        public static readonly Color Danger = Color.FromArgb(166, 29, 53);

        private static readonly Font ColumnFont = new Font("Segoe UI Semibold", 9F);

        public static void Window(Form form, string title, int width, int height)
        {
            form.Text = title;
            form.StartPosition = FormStartPosition.CenterScreen;
            form.ClientSize = new Size(width, height);
            form.Font = new Font("Segoe UI", 10F);
            form.BackColor = Paper;
            form.ForeColor = Ink;
            form.AutoScaleMode = AutoScaleMode.Font;
        }

        public static Button Button(string text, EventHandler action = null, bool primary = false)
        {
            var button = new Button { Text = text, AutoSize = true, MinimumSize = new Size(0, 35), FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Teal : Color.White, ForeColor = primary ? Color.White : Ink,
                Padding = new Padding(10, 0, 10, 0), Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 7, 6), UseVisualStyleBackColor = false };
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = Line;
            button.FlatAppearance.MouseOverBackColor = primary ? Deep : Color.FromArgb(231, 243, 242);
            button.FlatAppearance.MouseDownBackColor = primary ? Deep : Color.FromArgb(218, 239, 236);
            if (primary)
                button.EnabledChanged += (s, e) => button.BackColor = button.Enabled ? Teal : Line;
            if (action != null) button.Click += action;
            return button;
        }

        public static Label Label(string text, float size = 10, bool bold = false) =>
            new Label { Text = text, AutoSize = true, Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
                Margin = new Padding(1, 5, 9, 6), ForeColor = Ink };

        public static DataGridView Grid()
        {
            var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                RowHeadersVisible = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                BackgroundColor = Color.White, BorderStyle = BorderStyle.None, GridColor = Line,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single,
                EnableHeadersVisualStyles = false, ColumnHeadersHeight = 42, RowTemplate = { Height = 38 } };
            grid.ColumnHeadersDefaultCellStyle.BackColor = Paper;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Ink;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Paper;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Ink;
            grid.ColumnHeadersDefaultCellStyle.Font = ColumnFont;
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(8, 3, 8, 3);
            grid.DefaultCellStyle.ForeColor = Ink;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(219, 244, 239);
            grid.DefaultCellStyle.SelectionForeColor = Deep;
            grid.DefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
            return grid;
        }

        public static void EmptyGrid(DataGridView grid, string message)
        {
            grid.Paint += (s, e) =>
            {
                if (grid.Rows.Count != 0) return;
                int top = grid.ColumnHeadersVisible ? grid.ColumnHeadersHeight : 0;
                var area = new Rectangle(12, top, Math.Max(0, grid.ClientSize.Width - 24), Math.Max(0, grid.ClientSize.Height - top));
                TextRenderer.DrawText(e.Graphics, message, grid.Font, area, Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            };
        }

        public static FlowLayoutPanel Bar() => new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 4)
        };
    }
}
