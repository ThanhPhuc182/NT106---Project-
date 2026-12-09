using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using SharedModels;
using PharmacyClient.DTO;

namespace PharmacyClient.GUI
{
    public partial class ResetPassword : Form
    {
        private readonly string _Email;
        public ResetPassword()
        {
            InitializeComponent();
        }

        public ResetPassword(string Email) : this()
        {
            _Email = Email;
        }

        private void btn_Close_Click(object sender, EventArgs e)
        {
            Close();
        }

        private async void btn_resetPass_Click(object sender, EventArgs e)
        {
            Cursor = Cursors.WaitCursor;
            btn_resetPass.Enabled = false;

            try
            {
                Packet Req = await NetworkClient.Instance.SendRequestAsync("RESET_PASS", new
                {
                    Email = _Email,
                    NewPassword = txt_newPass.Text,
                    ConfirmPassword = txt_confirmPass.Text,
                });

                if (!Req.Success)
                {
                    MessageBox.Show(Req.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else
                {
                    MessageBox.Show(Req.Message, "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    this.DialogResult = DialogResult.OK;
                    this.Close();
                }
            }
            catch(Exception ex)
            {
                MessageBox.Show("Lỗi hệ thống: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                Cursor = Cursors.Default;
                btn_resetPass.Enabled = true;
            }
        }

        private void checkBox_showPass_CheckedChanged(object sender, EventArgs e)
        {
            if (checkBox_showPass.Checked)
            {
                txt_confirmPass.PasswordChar = '\0';
            }
            else
            {
                txt_confirmPass.PasswordChar = '*';
            }
        }

        private void btn_Login_Click(object sender, EventArgs e)
        {
            this.DialogResult = DialogResult.OK;
            this.Close();
        }
    }
}
