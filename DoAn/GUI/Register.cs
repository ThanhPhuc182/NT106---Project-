using PharmacyClient.DTO;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SharedModels;
using System.Windows.Forms;

namespace PharmacyClient.GUI
{
    public partial class Register : Form
    {
        public Register()
        {
            InitializeComponent();
        }

        private void label6_Click(object sender, EventArgs e)
        {

        }

        private void button2_Click(object sender, EventArgs e)
        {

        }

        private void txt_username_TextChanged(object sender, EventArgs e)
        {

        }

        private void btn_Close_Click(object sender, EventArgs e)
        {
            this.Close();
        }

        private async void btn_signup_Click(object sender, EventArgs e)
        {
            btn_signup.Enabled = false;
            Cursor = Cursors.WaitCursor;

            try
            {
                Packet Req = await NetworkClient.Instance.SendRequestAsync("REGISTER", new
                {
                    Username = txt_username.Text.Trim(),
                    Email = txt_email.Text.Trim(),
                    Password = txt_password.Text,
                    ConfirmPassword = txt_confirmPass.Text,
                });

                MessageBox.Show(Req.Message, "Thông báo", MessageBoxButtons.OK,
                    Req.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                if (Req.Success) this.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi kết nối Server: " + ex.Message, "Lỗi mạng", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                Cursor = Cursors.Default;
                btn_signup.Enabled = true;
            }
        }

        private void btn_login_Click(object sender, EventArgs e)
        {
            this.Close();
        }

        private void checkBox_showPass_CheckedChanged(object sender, EventArgs e)
        {
           if(checkBox_showPass.Checked)
            {
                txt_password.PasswordChar = '\0';
            }
            else
            {
                txt_password.PasswordChar = '*';
            }
        }

        private void checkBox_showComfirmPass_CheckedChanged(object sender, EventArgs e)
        {
            if (checkBox_showComfirmPass.Checked)
            {
                txt_confirmPass.PasswordChar = '\0';
            }
            else
            {
                txt_confirmPass.PasswordChar = '*';
            }
        }
    }
}
