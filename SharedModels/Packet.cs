using Newtonsoft.Json;
using System;

namespace SharedModels
{
    public enum CommandType
    {
        LOGIN, LOGOUT, REGISTER, FORGOT_PASS, VERIFY_OTP, RESET_PASS,
        USERS, USER_SAVE, SESSIONS, KICK, AUDIT, PRODUCTS, PRODUCT_SAVE, LOTS,
        CUSTOMERS, CUSTOMER_SAVE, CUSTOMER_HISTORY, SUPPLIERS, SUPPLIER_SAVE, VOUCHERS, VOUCHER_SAVE,
        RULES, RULE_SAVE, SHIFT, SHIFT_OPEN, SHIFT_CLOSE, QUOTE, SALE, INVOICES,
        INVOICE, VOID_REQUEST, APPROVALS, APPROVAL_CREATE, APPROVAL_DECIDE,
        RX_SUBMIT, FILE, QUEUE, QUEUE_ADD, QUEUE_NEXT, SUBSCRIBE, DISPLAY,
        DISPLAY_GET, CHAT, CHAT_SEND, ALERTS, REPORT, NEAR_DATE, CLEARANCE_SAVE, SHIFTS, SALE_RESOLVE
    }

    public class RequestPacket
    {
        public string RequestId { get; set; }
        public string Action { get; set; }
        public string Data { get; set; }
        [JsonIgnore] public byte[] Attachment { get; set; }
    }

    public class ResponsePacket : RequestPacket
    {
        public bool Success { get; set; }
        public bool Rejected { get; set; }
        public string Message { get; set; }
    }

    // Retains the original wire shape for the existing login forms.
    public class Packet : ResponsePacket { }

    public static class PharmacyTime
    {
        private static readonly TimeZoneInfo BusinessZone = TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");
        public static DateTime Today => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, BusinessZone).Date;
        public static string BusinessDay => Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }
}
