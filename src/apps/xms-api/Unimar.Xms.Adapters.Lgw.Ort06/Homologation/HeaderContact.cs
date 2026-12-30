using System.Net.Mail;
using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

/// <summary>
/// El contacto de la cabecera de ORT-06. El nombre y el celular son los del contacto de la orden o, si no trae ninguno, los de
/// <c>DefaultContact</c>. El correo se elige aparte: el primero válido entre el del contacto de la orden, el de quien pide el envío en SIL
/// (quien transfiere la orden o quien la anula) y el de <c>DefaultContact</c>.
/// </summary>
public static class HeaderContact
{
    /// <summary>El contacto normalizado que viaja, o <c>null</c> si no hay ningún dato; sin ningún correo válido, va sin correo.</summary>
    public static Ort06Contact? Of(Ort06OrderData data, string? senderEmail, Ort06DefaultContact? configured)
    {
        ArgumentNullException.ThrowIfNull(data);
        var own = Normalized(data.Customer?.Contact);
        var fallback = Normalized(new Ort06Contact { Name = configured?.Name, Mail = configured?.Mail, Mobile = configured?.Mobile });
        var named = own ?? fallback;
        string?[] mails = [own?.Mail, TextNormalizer.Clean(senderEmail), fallback?.Mail];
        return Normalized(new Ort06Contact
        {
            Name = named?.Name,
            Mail = Array.Find(mails, IsValidMail),
            Mobile = named?.Mobile,
        });
    }

    /// <summary>Si es un correo que LOGAWARE admite: una sola dirección, con dominio completo y de hasta 60 caracteres.</summary>
    public static bool IsValidMail(string? mail) =>
        mail is { Length: > 0 and <= Ort06Limits.ContactMail }
        && !mail.Any(char.IsWhiteSpace)
        && MailAddress.TryCreate(mail, out var address)
        && address.Address == mail
        && address.Host.Contains('.', StringComparison.Ordinal);

    private static Ort06Contact? Normalized(Ort06Contact? contact)
    {
        if (contact is null)
        {
            return null;
        }

        var normalized = new Ort06Contact
        {
            Name = TextNormalizer.Clean(contact.Name),
            Mail = TextNormalizer.Clean(contact.Mail),
            Mobile = TextNormalizer.Digits(contact.Mobile),
        };
        return string.IsNullOrEmpty(normalized.Name) && string.IsNullOrEmpty(normalized.Mail) && string.IsNullOrEmpty(normalized.Mobile)
            ? null
            : normalized;
    }
}
