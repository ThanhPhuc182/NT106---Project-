using System;
using System.Collections.Generic;   
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using PharmacyServer.BLL;
using Newtonsoft.Json.Linq;
using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Net;
using SharedModels;
using System.Data.Common;
using System.Diagnostics.Eventing.Reader;
using Newtonsoft.Json;
using System.Web;
namespace PharmacyServer
{
    public class ServerEngine
    {
        private TcpListener Tcplistener;
        private readonly ConcurrentDictionary<string, ClientSession> session = new ConcurrentDictionary<string, ClientSession>();
        private readonly UserBLL userBLL = new UserBLL();
        private bool isRunning;

        public void Start(int port = 8888)
        {
            userBLL.EnsureAdmin();
            Tcplistener = new TcpListener(IPAddress.Any, port);
            Tcplistener.Start();
            isRunning = true;

            Console.WriteLine($"[SERVER] Đang chay tại cổng {port}");
            Task.Run(() => AcceptTcpClient());
        }

        private async Task AcceptTcpClient()
        {
            while (isRunning)
            {
                try
                {
                    TcpClient rawClient = await Tcplistener.AcceptTcpClientAsync();
                    var _session = new ClientSession(rawClient);
                    session[_session.SessionId] = _session;

                    Console.WriteLine($"[+] Client kết nối: {rawClient.Client.RemoteEndPoint}) (ID: {_session.SessionId} | Tổng: {session.Count}");
                    _= Task.Run(() => HandleClientLoopAsync(_session));
                }
                catch
                {
                    break;
                }
            }
        }

        private async Task HandleClientLoopAsync(ClientSession _session)
        {
            try
            {
                while(isRunning && _session.TcpClient.Connected)
                {
                    Packet req = await TcpFraming.ReceivePacketAsync(_session.Stream);
                    if (req == null) break;

                    await RoutePacketAsync(_session, req);
                }
            }
            catch(Exception e)
            {
                Console.WriteLine($"[!] Lỗi session {_session.SessionId}: {e.Message}");
            }
            finally
            {
                session.TryRemove(_session.SessionId, out _);
                _session.TcpClient.Close();
                Console.WriteLine($"[-] Ngắt kết nối: {_session.Username} (ID: {_session.SessionId}) | Còn lại: {session.Count}");
            }
        }

        private async Task RoutePacketAsync(ClientSession _session, Packet req)
        {
            Console.WriteLine($"[REQ] Từ [{_session.Username}] -> Action: {req.Action}");
            JObject data = String.IsNullOrEmpty(req.Data) ? new JObject() : JObject.Parse(req.Data);

            switch (req.Action)
            {
                case "LOGIN":
                    AuthResult loginResult = userBLL.Login((string)data["Username"], (string)data["Password"]);
                    if (loginResult.Success)
                    {
                        _session.Username = loginResult.User.Username;
                        _session.Role = loginResult.User.Role;
                    }

                    await SendToClientAsync(_session, new Packet
                    {
                        RequestId = req.RequestId,
                        Action = "LOGIN_RES",
                        Success = loginResult.Success,
                        Message = loginResult.Message,
                        Data = loginResult.Success ? JsonConvert.SerializeObject(loginResult.User) : null
                    });
                    break;
                case "REGISTER":
                    AuthResult registerResult = userBLL.Register(
                        (string)data["Username"], (string)data["Email"],
                        (string)data["Password"], (string)data["ConfirmPassword"]);
                    await SendToClientAsync(_session, new Packet
                    {
                        RequestId = req.RequestId,
                        Action = "REGISTER_RES",
                        Success = registerResult.Success,
                        Message = registerResult.Message,
                    });
                    break;
                case "FORGOT_PASS":
                    AuthResult forgotResult = userBLL.SendForgotPasswordOtp((string)data["Email"]);
                    await SendToClientAsync(_session, new Packet
                    {
                        RequestId = req.RequestId,
                        Action = "FORGOT_PASS_RES",
                        Success = forgotResult.Success,
                        Message = forgotResult.Message,
                    });
                    break;
                case "VERIFY_OTP":
                    AuthResult optResult = userBLL.VerifyOTP((string)data["Email"], (string)data["Otp"]);
                    await SendToClientAsync(_session, new Packet
                    {
                        RequestId = req.RequestId,
                        Action = "VERIFY_OTP_RES",
                        Success = optResult.Success,
                        Message = optResult.Message,
                    });
                    break;
                case "RESET_PASS":
                    AuthResult resetResult = userBLL.ResetPassword((string)data["Email"], (string)data["NewPassword"], (string)data["ConfirmPassword"]);
                    await SendToClientAsync(_session, new Packet
                    {
                        RequestId = req.RequestId,
                        Action = "RESET_PASS_RES",
                        Success = resetResult.Success,
                        Message= resetResult.Message,
                    });
                    break;
                case "SYNC":
                    await BroadcastAsync(req, _session.SessionId);
                    break;
            }
        }

        private async Task SendToClientAsync(ClientSession _session, Packet packet)
        {
            await _session.WriteLock.WaitAsync();

            try
            {
                if (_session.TcpClient.Connected)
                {
                    await TcpFraming.SendPacketAsync(_session.Stream, packet);
                }
            }
            finally
            {
                _session.WriteLock.Release();
            }
        }

        private async Task BroadcastAsync(Packet packet, string excludeSessionId = null)
        {
            foreach(var kvp in session)
            {
                if (kvp.Key == excludeSessionId) continue;
                await SendToClientAsync(kvp.Value, packet);
            }
        }
    }
}
