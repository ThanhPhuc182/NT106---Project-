using PharmacyUi;
using System.Drawing;
using System.Windows.Forms;

namespace PharmacyClient.GUI
{
    internal static class ClientTheme
    {
        public static AntdUI.Panel Card(Padding padding, Padding margin) => new AntdUI.Panel
        {
            Dock = DockStyle.Fill,
            Back = Color.White,
            Radius = 12,
            BorderWidth = 1,
            BorderColor = Theme.Line,
            Padding = padding,
            Margin = margin
        };
    }
}
