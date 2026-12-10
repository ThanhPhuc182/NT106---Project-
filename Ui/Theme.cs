using System;
using System.Drawing;
using System.Windows.Forms;

namespace PharmacyUi
{
    internal static class Theme
    {
        public static readonly Color Teal = Color.FromArgb(27, 72, 76);
        public static readonly Color Deep = Color.FromArgb(17, 52, 56);
        public static readonly Color Mint = Color.FromArgb(111, 226, 204);
        public static readonly Color Paper = Color.FromArgb(240, 246, 246);
        public static readonly Color Ink = Color.FromArgb(20, 48, 53);
        public static readonly Color Danger = Color.FromArgb(171, 32, 49);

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

        public static Button Button(string text, EventHandler action = null)
        {
            var button = new Button { Text = text, AutoSize = true, Height = 36, FlatStyle = FlatStyle.Flat,
                BackColor = Teal, ForeColor = Color.White, Padding = new Padding(9, 0, 9, 0), Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 7, 6), UseVisualStyleBackColor = false };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = Deep;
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
                BackgroundColor = Color.White, BorderStyle = BorderStyle.None, GridColor = Paper,
                EnableHeadersVisualStyles = false, ColumnHeadersHeight = 37, RowTemplate = { Height = 32 } };
            grid.ColumnHeadersDefaultCellStyle.BackColor = Teal;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
            grid.DefaultCellStyle.ForeColor = Ink;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(207, 244, 236);
            grid.DefaultCellStyle.SelectionForeColor = Deep;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Paper;
            return grid;
        }

        public static FlowLayoutPanel Bar() => new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 4)
        };
    }
}
