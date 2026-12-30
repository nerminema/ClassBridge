namespace ClassBridge.Client.Services;

// WhatsApp "click to chat" links: the message opens ready to send and the
// person sends it themselves. The messages are in Arabic for the families.
public static class WhatsApp
{
    // Without a usable number WhatsApp asks whom to send to.
    public static string Link(string text, string? phone = null) =>
        $"https://wa.me/{Number(phone)}?text={Uri.EscapeDataString(text)}";

    // International digits without "+". An Egyptian mobile (01xxxxxxxxx) gets
    // the country code; other local formats are left for the sender to pick.
    public static string Number(string? phone)
    {
        var text = (phone ?? string.Empty).Trim();
        var digits = string.Concat(text.Where(char.IsDigit).Select(c => (int)char.GetNumericValue(c)));

        if (digits.StartsWith("00")) return digits[2..];
        if (text.StartsWith('+')) return digits;
        if (digits.Length == 11 && digits.StartsWith("01")) return "2" + digits;
        return digits.Length == 12 && digits.StartsWith("20") ? digits : string.Empty;
    }
}
