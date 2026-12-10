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

namespace PharmacyClient.GUI
{
    public partial class Login : Form
    {
        public Login()
        {
            InitializeComponent();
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
