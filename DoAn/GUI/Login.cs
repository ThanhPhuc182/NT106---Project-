using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using SharedModels;
using Newtonsoft.Json;
using PharmacyClient.DTO;
using PharmacyUi;

namespace PharmacyClient.GUI
{
    public partial class Login : Form
    {
        public Login()
        {
            InitializeComponent();
            ArrangeLogin();
        }

        private void ArrangeLogin()
        {
            Theme.Window(this, "Nhà thuốc • Đăng nhập", 850, 525);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            pictureBox2.Visible = btn_Close.Visible = lb_question.Visible = lb_username.Visible = lb_password.Visible = false;
            foreach (Control control in panel1.Controls) control.Visible = false;
            panel1.Dock = DockStyle.Fill;
            panel1.Margin = Padding.Empty;
            panel1.BackColor = Theme.Deep;

            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var brand = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
                Padding = new Padding(30, 36, 24, 20), BackColor = Theme.Deep };
            brand.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
            brand.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            brand.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
            var name = Theme.Label("✚  Nhà thuốc", 25, true);
            name.ForeColor = Theme.Mint;
            name.Margin = Padding.Empty;
            brand.Controls.Add(name, 0, 1);
            var description = Theme.Label("Bán hàng, kho và điều phối quầy", 11);
            description.ForeColor = Color.FromArgb(202, 229, 225);
            description.Margin = new Padding(0, 16, 0, 0);
            brand.Controls.Add(description, 0, 2);
            panel1.Controls.Add(brand);
            shell.Controls.Add(panel1, 0, 0);

            var surface = ClientTheme.Card(new Padding(23, 15, 23, 13), new Padding(24));
            var form = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 10, BackColor = Color.Transparent };
            form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            form.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            foreach (float height in new[] { 57f, 30f, 42f, 30f, 42f, 46f, 46f, 46f })
                form.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            form.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            form.Controls.Add(Theme.Label("Đăng nhập", 24, true), 0, 1);

            txt_username.Dock = txt_password.Dock = DockStyle.Fill;
            txt_username.BorderStyle = txt_password.BorderStyle = BorderStyle.FixedSingle;
            txt_username.Font = txt_password.Font = new Font("Segoe UI", 11F);
            txt_username.AccessibleName = "Tên đăng nhập";
            txt_password.AccessibleName = "Mật khẩu";
            form.Controls.Add(Theme.Label("Tên đăng nhập", 10, true), 0, 2);
            form.Controls.Add(txt_username, 0, 3);
            form.Controls.Add(Theme.Label("Mật khẩu", 10, true), 0, 4);
            form.Controls.Add(txt_password, 0, 5);
            var options = Theme.Bar();
            checkBox_ShowPass.Text = "Hiện mật khẩu";
            checkBox_ShowPass.ForeColor = Theme.Muted;
            linkLabel_forgotPass.Text = "Quên mật khẩu?";
            linkLabel_forgotPass.LinkColor = Theme.Teal;
            options.Controls.AddRange(new Control[] { checkBox_ShowPass, linkLabel_forgotPass });
            form.Controls.Add(options, 0, 6);
            foreach (Button button in new[] { btn_SignIn, btn_Register })
            {
                bool primary = button == btn_SignIn;
                button.Dock = DockStyle.Fill;
                button.Margin = new Padding(3, 0, 3, 6);
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderSize = primary ? 0 : 1;
                button.FlatAppearance.BorderColor = Theme.Line;
                button.FlatAppearance.MouseOverBackColor = primary ? Theme.Deep : Theme.Paper;
                button.BackColor = primary ? Theme.Teal : Color.White;
                button.ForeColor = primary ? Color.White : Theme.Ink;
                button.Font = new Font("Segoe UI Semibold", 10F);
            }
            btn_SignIn.Text = "Đăng nhập";
            btn_Register.Text = "Tạo tài khoản";
            form.Controls.Add(btn_SignIn, 0, 7);
            form.Controls.Add(btn_Register, 0, 8);
            AcceptButton = btn_SignIn;
            surface.Controls.Add(form);
            shell.Controls.Add(surface, 1, 0);
            Controls.Add(shell);
            shell.BringToFront();
            Shown += (s, e) => txt_username.Focus();
        }


        private void panel1_Paint(object sender, PaintEventArgs e)
        {

        }

        private void label2_Click(object sender, EventArgs e)
        {

        }

        private void lb_slogan_Click(object sender, EventArgs e)
        {

        }

        private async void btn_SignIn_Click(object sender, EventArgs e)
        {
            btn_SignIn.Enabled = false;
            Cursor = Cursors.WaitCursor;
            try
            {
                Packet Req = await NetworkClient.Instance.SendRequestAsync("LOGIN", new
                {
                    Username = txt_username.Text,
                    Password = txt_password.Text,
                });

                if (!Req.Success)
                {
                    MessageBox.Show(Req.Message, "Đăng nhập thất bại", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                UserDTO employee = JsonConvert.DeserializeObject<UserDTO>(Req.Data);
                UserSession.UserCurrent = employee;
                txt_password.Clear();
                bool kicked;
                try
                {
                    using (var dashboard = new Dashboard(employee))
                    {
                        Hide();
                        dashboard.ShowDialog();
                        kicked = dashboard.WasKicked;
                    }
                    if (!kicked) await NetworkClient.Instance.Connection.RequestAsync(CommandType.LOGOUT);
                }
                finally
                {
                    await NetworkClient.Instance.Connection.DisconnectAsync();
                    UserSession.Clear();
                    Show();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể kết nối tới Server: " + ex.Message, "Lỗi mạng", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                Cursor = Cursors.Default;
                btn_SignIn.Enabled = true;
            }
        }

        private void linkLabel_forgotPass_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            OpenChildForm(new ForgotPassword());
        }

        private void btn_Close_Click(object sender, EventArgs e)
        {
            Application.Exit();
        }

        private void OpenChildForm(Form childForm)
        {
            this.Hide();
            using (childForm)
            {
                childForm.ShowDialog();
            }
            this.Show();
        }
        private void btn_Register_Click(object sender, EventArgs e)
        {
            OpenChildForm(new Register());
        }

        private void checkBox_ShowPass_CheckedChanged(object sender, EventArgs e)
        {
            if (checkBox_ShowPass.Checked)
            {
                txt_password.PasswordChar = '\0';
            }
            else
            {
                txt_password.PasswordChar = '*';
            }
        }

        private async void Login_Load(object sender, EventArgs e)
        {
            try
            {
                await NetworkClient.Instance.ConnectAsync();
            }
            catch
            {
            }
        }
    }
}
