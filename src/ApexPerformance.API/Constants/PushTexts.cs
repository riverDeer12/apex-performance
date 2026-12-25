using System.Globalization;
using ApexPerformance.API.Database.Entities;

namespace ApexPerformance.API.Constants;

/// <summary>
/// Device token that gets a push, with the language of the app on it and
/// its user, who also gets the notification in the app's list.
/// </summary>
public record PushRecipient(string Token, string? Language, Guid? UserId = null);

/// <summary>
/// Title and body of a push notification.
/// </summary>
public record PushText(string Title, string Body);

/// <summary>
/// "Training in progress", "Training ended" and "End training" of a Live Activity.
/// </summary>
public record LiveActivityText(string InProgress, string Ended, string End);

/// <summary>
/// Push notification texts in the languages of the mobile app. Each device
/// gets them in the language its app runs in; tokens registered before the
/// app sent its language get Croatian, the app's main language.
/// </summary>
public static class PushTexts
{
    public const string Croatian = "hr";
    public const string English = "en";
    public const string Italian = "it";
    public const string German = "de";

    private static readonly string[] Supported = [Croatian, English, Italian, German];

    /// <summary>
    /// "hr", "en", "it" or "de" from a language code like "en-US", null when not supported.
    /// </summary>
    public static string? Normalize(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
            return null;

        var code = language.Trim().ToLowerInvariant();
        code = code.Length > 2 ? code[..2] : code;

        return Supported.Contains(code) ? code : null;
    }

    // The message itself is not in the push, it goes through Firebase and shows on the lock screen.
    public static PushText ChatMessage(string language, string senderName) => Pick(language,
        new("Nova poruka", $"Nova poruka od: {senderName}"),
        new("New message", $"New message from {senderName}"),
        new("Nuovo messaggio", $"Nuovo messaggio da: {senderName}"),
        new("Neue Nachricht", $"Neue Nachricht von {senderName}"));

    public static PushText BodyMeasurement(string language) => Pick(language,
        new("Novo mjerenje", "Trener je dodao novo mjerenje tijela."),
        new("New body measurement", "Your coach added a new body measurement."),
        new("Nuova misurazione", "Il tuo coach ha aggiunto una nuova misurazione corporea."),
        new("Neue Körpermessung", "Dein Coach hat eine neue Körpermessung hinzugefügt."));

    public static PushText Training(string language, string name) => Pick(language,
        new("Novi trening", $"Trener ti je dodao trening: {name}"),
        new("New training", $"Your coach added a training: {name}"),
        new("Nuovo allenamento", $"Il tuo coach ha aggiunto un allenamento: {name}"),
        new("Neues Training", $"Dein Coach hat ein Training hinzugefügt: {name}"));

    public static PushText TrainingUpdated(string language, string name) => Pick(language,
        new("Trening ažuriran", $"Trener je ažurirao tvoj trening: {name}"),
        new("Training updated", $"Your coach updated your training: {name}"),
        new("Allenamento aggiornato", $"Il tuo coach ha aggiornato il tuo allenamento: {name}"),
        new("Training aktualisiert", $"Dein Coach hat dein Training aktualisiert: {name}"));

    /// <summary>
    /// To the coach: the training they started is still running an hour later.
    /// <paramref name="training"/> is "name · client".
    /// </summary>
    public static PushText TrainingEndReminder(string language, string training) => Pick(language,
        new("Trening još traje", $"{training} traje već sat vremena. Želiš li ga završiti?"),
        new("Training still running", $"{training} has been running for an hour. Do you want to end this training?"),
        new("Allenamento ancora in corso", $"{training} è in corso da un'ora. Vuoi terminare l'allenamento?"),
        new("Training läuft noch", $"{training} läuft schon seit einer Stunde. Möchtest du das Training beenden?"));

    /// <summary>
    /// Texts of a training's Live Activity, the same as the iOS app's
    /// ("training_in_progress", "training_ended", "end_training").
    /// </summary>
    public static LiveActivityText LiveActivity(string language) => Normalize(language) switch
    {
        English => new("Training in progress", "End", "End training"),
        Italian => new("Allenamento in corso", "Fine", "Termina allenamento"),
        German => new("Training läuft", "Ende", "Training beenden"),
        _ => new("Trening je u tijeku", "Kraj", "Završi trening")
    };

    /// <summary>
    /// "End session (3)": the end button of a session's Live Activity on the coach's iPhone, which
    /// ends every training of the session. The same as the iOS app's "end_session_count".
    /// </summary>
    public static string EndSession(string language, int clients) => Normalize(language) switch
    {
        English => $"End session ({clients})",
        Italian => $"Termina sessione ({clients})",
        German => $"Session beenden ({clients})",
        _ => $"Završi sesiju ({clients})"
    };

    public static PushText MonthlyReview(string language) => Pick(language,
        new("Mjesečni review", "Trener je napisao review tvog mjeseca."),
        new("Monthly review", "Your coach wrote the review of your month."),
        new("Revisione mensile", "Il tuo coach ha scritto la revisione del tuo mese."),
        new("Monatsrückblick", "Dein Coach hat den Rückblick auf deinen Monat geschrieben."));

    public static PushText ClientGoal(string language) => Pick(language,
        new("Cilj i plan", "Trener je ažurirao tvoj cilj i plan."),
        new("Goal and plan", "Your coach updated your goal and plan."),
        new("Obiettivo e piano", "Il tuo coach ha aggiornato il tuo obiettivo e piano."),
        new("Ziel und Plan", "Dein Coach hat dein Ziel und deinen Plan aktualisiert."));

    /// <summary>
    /// To the client, with the low credits email (1 training left in the
    /// package) or the no credits email (<paramref name="credits"/> 0).
    /// </summary>
    public static PushText PackageReminder(string language, int credits) => credits > 0
        ? Pick(language,
            new("Paket uskoro istječe",
                "Ostao ti je još 1 trening u paketu. Obnovi paket na vrijeme da ne bude prekida."),
            new("Package running out",
                "You have 1 training left in your package. Renew it soon to avoid any interruption."),
            new("Pacchetto in esaurimento",
                "Ti resta 1 allenamento nel pacchetto. Rinnovalo presto per evitare interruzioni."),
            new("Paket läuft bald ab",
                "Du hast noch 1 Training in deinem Paket. Verlängere es bald, damit es keine Unterbrechung gibt."))
        : Pick(language,
            new("Paket je istekao",
                "Nemaš više treninga u paketu. Obnovi paket da ne bude prekida."),
            new("Package used up",
                "You have no trainings left in your package. Renew it to avoid any interruption."),
            new("Pacchetto esaurito",
                "Non ti restano allenamenti nel pacchetto. Rinnovalo per evitare interruzioni."),
            new("Paket aufgebraucht",
                "Du hast keine Trainings mehr in deinem Paket. Verlängere es, damit es keine Unterbrechung gibt."));

    public static PushText MonthlyReviewReminder(string language, int count) => Pick(language,
        new("Mjesečni reviewi", $"Klijenata bez mjesečnog reviewa: {count}. Napiši ih prije 1. u mjesecu."),
        new("Monthly reviews", $"{count} client(s) still have no monthly review. Write it before the 1st."),
        new("Revisioni mensili", $"Clienti senza revisione mensile: {count}. Scrivila prima del 1° del mese."),
        new("Monatsrückblicke", $"Kunden ohne Monatsrückblick: {count}. Schreibe ihn vor dem 1. des Monats."));

    public static PushText CancelationRequest(string language, string clientName) => Pick(language,
        new("Zahtjev za termin", $"Novi zahtjev za otkazivanje od: {clientName}"),
        new("Appointment request", $"You have a new cancelation request from {clientName}"),
        new("Richiesta di appuntamento", $"Nuova richiesta di cancellazione da: {clientName}"),
        new("Terminanfrage", $"Neue Stornierungsanfrage von {clientName}"));

    public static PushText JoinRequest(string language, string clientName) => Pick(language,
        new("Zahtjev za termin", $"Novi zahtjev za pridruživanje od: {clientName}"),
        new("Appointment request", $"You have a new join request from {clientName}"),
        new("Richiesta di appuntamento", $"Nuova richiesta di partecipazione da: {clientName}"),
        new("Terminanfrage", $"Neue Teilnahmeanfrage von {clientName}"));

    public static PushText AppointmentRequested(string language) => Pick(language,
        new("Zahtjev za termin", "Zatražen je novi termin."),
        new("Appointment request", "A new appointment was requested."),
        new("Richiesta di appuntamento", "È stato richiesto un nuovo appuntamento."),
        new("Terminanfrage", "Ein neuer Termin wurde angefragt."));

    public static PushText AppointmentUpdated(string language, string status) => Pick(language,
        new("Promjena termina", $"Tvoj termin je {Status(Croatian, status)}."),
        new("Appointment update", $"Your appointment has been {Status(English, status)}."),
        new("Aggiornamento appuntamento", $"Il tuo appuntamento è stato {Status(Italian, status)}."),
        new("Terminänderung", $"Dein Termin wurde {Status(German, status)}."));

    public enum ReminderDay { Today, Tomorrow, Other }

    /// <summary>
    /// To the client two hours before an approved appointment: "Trening za 2 h",
    /// "Danas u 18:00 · Ivan Horvat". <paramref name="date"/> ("24.11.") only
    /// for <see cref="ReminderDay.Other"/>; no coach, no " · coach".
    /// </summary>
    public static PushText AppointmentReminder(string language, ReminderDay day, string time, string date,
        string coaches)
    {
        var coach = string.IsNullOrWhiteSpace(coaches) ? "" : $" · {coaches}";

        return Pick(language,
            new("Trening za 2 h", day switch
            {
                ReminderDay.Today => $"Danas u {time}{coach}",
                ReminderDay.Tomorrow => $"Sutra u {time}{coach}",
                _ => $"{date} u {time}{coach}"
            }),
            new("Training in 2 h", day switch
            {
                ReminderDay.Today => $"Today at {time}{coach}",
                ReminderDay.Tomorrow => $"Tomorrow at {time}{coach}",
                _ => $"{date} at {time}{coach}"
            }),
            new("Allenamento tra 2 h", day switch
            {
                ReminderDay.Today => $"Oggi alle {time}{coach}",
                ReminderDay.Tomorrow => $"Domani alle {time}{coach}",
                _ => $"{date} alle {time}{coach}"
            }),
            new("Training in 2 Std.", day switch
            {
                ReminderDay.Today => $"Heute um {time}{coach}",
                ReminderDay.Tomorrow => $"Morgen um {time}{coach}",
                _ => $"{date} um {time}{coach}"
            }));
    }

    public static PushText WeeklySchedule(string language, IEnumerable<Appointment> appointments) => Pick(language,
        new("Tvoj raspored treninga za idući tjedan je spreman", ScheduleBody(Croatian, appointments)),
        new("Your weekly training schedule is ready", ScheduleBody(English, appointments)),
        new("Il tuo programma di allenamento settimanale è pronto", ScheduleBody(Italian, appointments)),
        new("Dein Trainingsplan für nächste Woche ist fertig", ScheduleBody(German, appointments)));

    // "Monday, 06:15:00 - 07:15:00 - type - coach", the day in the device's language.
    private static string ScheduleBody(string language, IEnumerable<Appointment> appointments)
    {
        var culture = CultureInfo.GetCultureInfo(language);

        return string.Join("\n", appointments.Select(appointment =>
        {
            var day = culture.TextInfo.ToTitleCase(culture.DateTimeFormat.GetDayName((DayOfWeek)appointment.TimeSlot.Day));
            var time = $"{appointment.TimeSlot.StartTime} - {appointment.TimeSlot.EndTime}";
            var coach = appointment.Coaches.First().Coach.FullName;
            return $"{day}, {time} - {appointment.AppointmentType.Name} - {coach}";
        }));
    }

    private static string Status(string language, string status) => (language, status) switch
    {
        (Croatian, BusinessStatuses.Approved) => "odobren",
        (Croatian, BusinessStatuses.Declined) => "odbijen",
        (Croatian, BusinessStatuses.Pending) => "na čekanju",
        (Croatian, BusinessStatuses.Canceled) => "otkazan",
        (Croatian, BusinessStatuses.InProgress) => "u tijeku",
        (Italian, BusinessStatuses.Approved) => "approvato",
        (Italian, BusinessStatuses.Declined) => "rifiutato",
        (Italian, BusinessStatuses.Pending) => "in attesa",
        (Italian, BusinessStatuses.Canceled) => "cancellato",
        (Italian, BusinessStatuses.InProgress) => "in corso",
        (German, BusinessStatuses.Approved) => "bestätigt",
        (German, BusinessStatuses.Declined) => "abgelehnt",
        (German, BusinessStatuses.Pending) => "vorgemerkt",
        (German, BusinessStatuses.Canceled) => "abgesagt",
        (German, BusinessStatuses.InProgress) => "begonnen",
        (English, BusinessStatuses.InProgress) => "in progress",
        _ => status.ToLowerInvariant()
    };

    private static PushText Pick(string language, PushText croatian, PushText english, PushText italian,
        PushText german)
        => language switch
        {
            English => english,
            Italian => italian,
            German => german,
            _ => croatian
        };
}
