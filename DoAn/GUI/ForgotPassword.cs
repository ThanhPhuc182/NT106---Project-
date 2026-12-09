using PharmacyClient.DTO;
using SharedModels;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PharmacyClient.GUI
{
    public partial class ForgotPassword : Form
    {
        public ForgotPassword()
        {
            InitializeComponent();
        }

        private void ForgotPassword_Load(object sender, EventArgs e)
        {

        }

        private void label4_Click(object sender, EventArgs e)
        {

        }

        private void lb_email_Click(object sender, EventArgs e)
        {

        }

        private void btn_Close_Click(object sender, EventArgs e)
        {
            Close();
        }

        private async void  btn_sendCode_Click(object sender, EventArgs e)
        {
            string email = txt_email.Text;
            btn_sendCode.Enabled = false;
            Cursor = Cursors.WaitCursor;

            try
            {
                Packet Req = await NetworkClient.Instance.SendRequestAsync("FORGOT_PASS", new
                {
                    Email = txt_email.Text.Trim()
                });

                MessageBox.Show(Req.Message, "Thông báo", MessageBoxButtons.OK,
                    Req.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);

                if (Req.Success)
                {
                    txt_email.ReadOnly = true;
                    txt_enterCode.Focus();
                }
            }
            catch(Exception ex)
            {
                MessageBox.Show("Lỗi kết nối Server: " + ex.Message, "Lỗi mạng", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                Cursor = Cursors.Default;
                btn_sendCode.Enabled = true;
            }
        }

        private async void btn_verify_Click(object sender, EventArgs e)
        {
            btn_verify.Enabled = false;
            Cursor = Cursors.WaitCursor;

            try
            {
                Packet Req = await NetworkClient.Instance.SendRequestAsync("VERIFY_OTP", new
                {
                    Email = txt_email.Text.Trim(),
                    Otp = txt_enterCode.Text
                });

                MessageBox.Show(Req.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Warning);

                if (Req.Success)
                {
                    ResetPassword resetpassword = new ResetPassword(txt_email.Text.Trim());
                    this.Hide();
                    if (resetpassword.ShowDialog() == DialogResult.OK)
                    {
                        this.Close();
                    }
                    else
                    {
                        this.Show();
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi kết nối Server: " + ex.Message, "Lỗi mạng", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
                btn_verify.Enabled = true;
            }
        }
    }
}
