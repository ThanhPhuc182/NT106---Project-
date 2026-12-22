using Newtonsoft.Json.Linq;
using PharmacyUi;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PharmacyClient.GUI
{
    internal sealed class Field
    {
        public readonly string Key, Label, Default;
        public readonly string[] Choices;
        public readonly bool Secret;
        public Field(string key, string label, string defaultValue = "", params string[] choices)
        { Key = key; Label = label; Default = defaultValue; Choices = choices; Secret = key == "Password"; }
    }

    internal sealed class EditDialog : Form
    {
        private readonly List<Tuple<Field, Control>> inputs = new List<Tuple<Field, Control>>();
        private sealed class Choice
        {
            public string Value { get; }
            public Choice(string value) { Value = value; }
            public override string ToString() => Dashboard.DisplayValue(Value);
        }
        public EditDialog(string title, JObject original, params Field[] fields)
        {
            Theme.Window(this, title, 585, Math.Min(650, 110 + fields.Length * 43));
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = MaximizeBox = false;
            ShowInTaskbar = false;
            var area = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(18, 10, 18, 4) };
            var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            foreach (var field in fields)
            {
                JToken token = original?[field.Key];
                string value = token == null || token.Type == JTokenType.Null ? field.Default :
                    token.Type == JTokenType.Boolean ? ((bool)token ? "true" : "false") : (string)token;
                Control input;
                if (field.Choices.Length > 0)
                {
                    var combo = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
                    foreach (string choice in field.Choices) combo.Items.Add(new Choice(choice));
                    combo.SelectedIndex = Math.Max(0, Array.IndexOf(field.Choices, value));
                    input = combo;
                }
                else input = new TextBox { Dock = DockStyle.Top, Text = field.Secret ? "" : value, UseSystemPasswordChar = field.Secret, MaxLength = 2000 };
                table.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
                int row = inputs.Count;
                table.Controls.Add(Theme.Label(field.Label), 0, row);
                table.Controls.Add(input, 1, row);
                inputs.Add(Tuple.Create(field, input));
            }
            var buttons = Theme.Bar();
            buttons.Dock = DockStyle.Bottom;
            buttons.Padding = new Padding(18, 5, 10, 8);
            var accept = Theme.Button("Xác nhận", primary: true);
            var cancel = Theme.Button("Đóng");
            accept.DialogResult = DialogResult.OK;
            cancel.DialogResult = DialogResult.Cancel;
            AcceptButton = accept;
            CancelButton = cancel;
            buttons.Controls.AddRange(new Control[] { accept, cancel });
            area.Controls.Add(table);
            Controls.Add(area);
            Controls.Add(buttons);
        }

        public JObject Values()
        {
            var value = new JObject();
            foreach (var input in inputs)
            {
                string text = input.Item2 is ComboBox combo ? ((Choice)combo.SelectedItem).Value : input.Item2.Text;
                value[input.Item1.Key] = text == "true" && input.Item1.Choices.Length > 0 ? new JValue(true) :
                    text == "false" && input.Item1.Choices.Length > 0 ? new JValue(false) : new JValue(text);
            }
            return value;
        }
    }
}
