using System.Net;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Database.Entities.Catalog;
using ApexPerformance.API.Features.Payments;
using ApexPerformance.API.Features.Workouts;
using ApexPerformance.API.Services.Interfaces;
using ApexPerformance.API.Utilities;
using MimeKit;
using Stripe.Checkout;
using SmtpClient = MailKit.Net.Smtp.SmtpClient;

namespace ApexPerformance.API.Services.Implementation;

public class EmailService : IEmailService
{
    private readonly IConfiguration _configuration;
    private readonly IAuthenticationService _authenticationService;

    public EmailService(IConfiguration configuration, IAuthenticationService authenticationService)
    {
        _configuration = configuration;
        _authenticationService = authenticationService;
    }

    public void SendAppointmentStatus(List<Client> clients, Appointment appointment, TimeSlot timeSlot)
    {
        foreach (var client in clients)
        {
            var message = new MimeMessage();

            message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
                _configuration["MailConfiguration:FromAddress"]));

            message.To.Add(new MailboxAddress(client.FullName, client.Email));

            message.Subject = appointment.AppointmentStatus.Name + " Appointment";

            var templatePath = Path.Combine(Directory.GetCurrentDirectory(), "Templates",
                "ClientAppointmentStatusEmail.html");

            var html = File.ReadAllText(templatePath);

            var statusColor = appointment.AppointmentStatus.Name switch
            {
                BusinessStatuses.Approved => "#1a7f37",
                BusinessStatuses.Pending => "#b45309",
                BusinessStatuses.InProgress => "#b45309",
                _ => "#c62828"
            };

            html = html.Replace("{{ClientFullName}}", Html(client.FullName));

            html = html.Replace("{{Description}}",
                "Your Appointment has been <span style=\"color:" + statusColor + ";text-decoration: underline;\">"
                + appointment.AppointmentStatus.Name +
                "</span>.");

            html = html.Replace("{{AppointmentTime}}", Html(timeSlot.Name));

            message.Body = new TextPart("html") { Text = html };

            ConnectToMailServer(message);
        }
    }

    public void SendAppointmentRequestEmail(List<Coach> coaches, List<Client> clients, Appointment appointment,
        TimeSlot timeSlot)
    {
        foreach (var coach in coaches)
        {
            var message = new MimeMessage();

            message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
                _configuration["MailConfiguration:FromAddress"]));

            message.To.Add(new MailboxAddress(coach.FullName, coach.Email));

            message.Subject = "You Have New Appointment Request";

            var templatePath = Path.Combine(Directory.GetCurrentDirectory(), "Templates",
                "NewAppointmentRequestEmail.html");

            var html = File.ReadAllText(templatePath);

            var clientsNames = string.Join(",", clients.Select(x => x.FullName));

            html = html.Replace("{{CoachFullName}}", Html(coach.FullName));

            html = html.Replace("{{Clients}}", Html(clientsNames));

            html = html.Replace("{{AppointmentTime}}", Html(timeSlot.Name));

            html = html.Replace("{{DashboardLink}}", _configuration["WebAppUrl"] + "/admin/dashboard");

            message.Body = new TextPart("html") { Text = html };

            ConnectToMailServer(message);
        }
    }

    public void SendResetPasswordEmail(User user)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(new MailboxAddress(user.UserName, user.Email));

        message.Subject = "Password Changed Successfully!";

        var templatePath = Path.Combine(Directory.GetCurrentDirectory(), "Templates", "ResetUserPasswordEmail.html");

        var html = File.ReadAllText(templatePath);

        html = html.Replace("{{Username}}", Html(user.UserName));

        message.Body = new TextPart("html") { Text = html };

        ConnectToMailServer(message);
    }

    public void SendForgotPasswordEmail(User user, string token)
    {
        var resetPasswordLink = $"{_configuration["WebAppUrl"]}/authentication/reset-password?token={token}";

        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(new MailboxAddress(user.UserName, user.Email));

        message.Subject = "Forgot Password Link";

        var templatePath = Path.Combine(Directory.GetCurrentDirectory(), "Templates", "ForgotPasswordEmail.html");

        var html = File.ReadAllText(templatePath);

        html = html.Replace("{{Username}}", Html(user.UserName));

        html = html.Replace("{{ResetPasswordLink}}", resetPasswordLink);

        message.Body = new TextPart("html") { Text = html };

        ConnectToMailServer(message);
    }

    public void SendWelcomeEmail(User user, string token)
    {
        var setPasswordLink = $"{_configuration["WebAppUrl"]}/authentication/reset-password?token={token}";

        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(new MailboxAddress(user.UserName, user.Email));

        message.Subject = "Welcome to Apex Performance";

        var templatePath = Path.Combine(Directory.GetCurrentDirectory(), "Templates", "WelcomeEmail.html");

        var html = File.ReadAllText(templatePath);

        html = html.Replace("{{Username}}", Html(user.UserName));

        html = html.Replace("{{SetPasswordLink}}", setPasswordLink);

        message.Body = new TextPart("html") { Text = html };

        ConnectToMailServer(message);
    }

    public void SendCredentialsEmail(User user, string setPasswordToken, int linkValidHours)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(new MailboxAddress(user.UserName, user.Email));

        message.Subject = "Dobrodošlica u Apex Performance - postavi lozinku";

        var templatePath = Path.Combine(Directory.GetCurrentDirectory(), "Templates", "CredentialsEmail.html");

        var html = File.ReadAllText(templatePath);

        html = html.Replace("{{Username}}", Html(user.UserName));

        html = html.Replace("{{SetPasswordLink}}",
            $"{_configuration["WebAppUrl"]}/authentication/reset-password?token={setPasswordToken}");

        html = html.Replace("{{ForgotPasswordLink}}", $"{_configuration["WebAppUrl"]}/authentication/login");

        html = html.Replace("{{LinkValidHours}}", linkValidHours.ToString());

        message.Body = new TextPart("html") { Text = html };

        ConnectToMailServer(message);
    }

    public void SendCancelationRequest(Client client, Appointment appointment)
    {
        var coaches = appointment.Coaches.Select(x => x.Coach).ToList();

        foreach (var coach in coaches)
        {
            var message = new MimeMessage();

            message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
                _configuration["MailConfiguration:FromAddress"]));

            message.To.Add(new MailboxAddress(coach.FullName, coach.Email));

            message.Subject = "You Have New Cancelation Request from: " + client.FullName;

            var templatePath =
                Path.Combine(Directory.GetCurrentDirectory(), "Templates", "CancelationRequestEmail.html");

            var clientsNames = string.Join(",", appointment.Clients.Select(x => x.Client.FullName));

            var html = File.ReadAllText(templatePath);

            html = html.Replace("{{ClientFullName}}", Html(client.FullName));

            html = html.Replace("{{CoachFullName}}", Html(coach.FullName));

            html = html.Replace("{{Clients}}", Html(clientsNames));

            html = html.Replace("{{Day}}", appointment.StartTime.ToString("dd.MM.yyyy"));

            html = html.Replace("{{StartTime}}", appointment.StartTime.ToString("HH:mm"));

            html = html.Replace("{{EndTime}}", appointment.EndTime.ToString("HH:mm"));

            html = html.Replace("{{DashboardLink}}", _configuration["WebAppUrl"] + "/admin/dashboard");

            message.Body = new TextPart("html") { Text = html };

            ConnectToMailServer(message);
        }
    }

    public void SendJoinRequest(Client client, Appointment appointment)
    {
        var coaches = appointment.Coaches.Select(x => x.Coach).ToList();

        foreach (var coach in coaches)
        {
            var message = new MimeMessage();

            message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
                _configuration["MailConfiguration:FromAddress"]));

            message.To.Add(new MailboxAddress(coach.FullName, coach.Email));

            message.Subject = "You Have New Join Request from: " + client.FullName;

            var templatePath =
                Path.Combine(Directory.GetCurrentDirectory(), "Templates", "JoinRequestEmail.html");

            var clientsNames = string.Join(",", appointment.Clients.Select(x => x.Client.FullName));

            var html = File.ReadAllText(templatePath);

            html = html.Replace("{{ClientFullName}}", Html(client.FullName));

            html = html.Replace("{{CoachFullName}}", Html(coach.FullName));

            html = html.Replace("{{Clients}}", Html(clientsNames));

            html = html.Replace("{{Day}}", appointment.StartTime.ToString("dd.MM.yyyy"));

            html = html.Replace("{{StartTime}}", appointment.StartTime.ToString("HH:mm"));

            html = html.Replace("{{EndTime}}", appointment.EndTime.ToString("HH:mm"));

            html = html.Replace("{{DashboardLink}}", _configuration["WebAppUrl"] + "/admin/dashboard");

            message.Body = new TextPart("html") { Text = html };

            ConnectToMailServer(message);
        }
    }

    public void SendWeekAppointmentsSchedule(Client client, string schedule)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(new MailboxAddress(client.FullName, client.Email));

        message.Subject = "Next Week Schedule " + client.FullName;

        var templatePath =
            Path.Combine(Directory.GetCurrentDirectory(), "Templates", "WeekAppointmentsSchedule.html");

        var html = File.ReadAllText(templatePath);

        html = html.Replace("{{Username}}", Html(client.FullName));

        html = html.Replace("{{Schedule}}", schedule);

        message.Body = new TextPart("html") { Text = html };

        ConnectToMailServer(message);
    }

    public void SendLowCreditsAlertEmail(Client client)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(new MailboxAddress(client.FullName, client.Email));

        message.Subject = "Low Credits Alert – Only 1 Credit Left";

        var templatePath =
            Path.Combine(Directory.GetCurrentDirectory(), "Templates", "LowCreditsAlertEmail.html");

        var html = File.ReadAllText(templatePath);

        html = html.Replace("{{ClientFullName}}", Html(client.FullName));

        message.Body = new TextPart("html") { Text = html };

        ConnectToMailServer(message);
    }

    public void SendNoCreditsEmail(Client client)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(new MailboxAddress(client.FullName, client.Email));

        message.Subject = "No Credits Available";

        var templatePath =
            Path.Combine(Directory.GetCurrentDirectory(), "Templates", "NoCreditsEmail.html");

        var html = File.ReadAllText(templatePath);

        html = html.Replace("{{ClientFullName}}", Html(client.FullName));

        message.Body = new TextPart("html") { Text = html };

        ConnectToMailServer(message);
    }

    public void SendJoinedAppointmentEmail(Appointment appointment, List<Client> appointmentClients,
        Client joiningClient)
    {
        foreach (var client in appointmentClients)
        {
            var message = new MimeMessage();

            message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
                _configuration["MailConfiguration:FromAddress"]));

            message.To.Add(new MailboxAddress(client.FullName, client.Email));

            message.Subject = joiningClient.FullName + " has joined your appointment";

            var templatePath = Path.Combine(Directory.GetCurrentDirectory(), "Templates",
                "ClientJoinedAppointmentEmail.html");

            var html = File.ReadAllText(templatePath);

            html = html.Replace("{{ClientFullName}}", Html(client.FullName));

            html = html.Replace("{{JoiningClientFullName}}", Html(joiningClient.FullName));

            html = html.Replace("{{AppointmentTime}}", Html(appointment.TimeSlot.Name));

            message.Body = new TextPart("html") { Text = html };

            ConnectToMailServer(message);
        }
    }

    public void SendBoxNowPdfLabel(string contactEmail, string parcelNumber, Stream pdfLabelStream)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress("ReViv Plus",
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(new MailboxAddress(contactEmail, contactEmail));

        message.Subject = "BoxNow PDF naljepnica za narudžbu: " + parcelNumber;

        var builder = new BodyBuilder
        {
            TextBody = "BoxNow PDF naljepnica je u privitku."
        };

        builder.Attachments.Add(
            fileName: parcelNumber + "_label.pdf",
            stream: pdfLabelStream,
            contentType: new ContentType("application", "pdf")
        );
        
        message.Body = builder.ToMessageBody();

        ConnectToMailServer(message);
    }

    public void SendPriceListAlertEmail(string contactEmail, string alertMessage)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress("ReViv Plus",
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(new MailboxAddress(contactEmail, contactEmail));

        message.Subject = "Upozorenje: cjenik za reviv-plus.com nije objavljen";

        message.Body = new TextPart("plain") { Text = alertMessage };

        ConnectToMailServer(message);
    }

    public void SendTrainingPriceListAlertEmail(string contactEmail, string alertMessage)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress("Apex Performance",
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(new MailboxAddress(contactEmail, contactEmail));

        message.Subject = "Upozorenje: cjenik treninga za apex-performance.fit nije objavljen";

        message.Body = new TextPart("plain") { Text = alertMessage };

        ConnectToMailServer(message);
    }

    public void SendFiscalizationReminderEmail(string contactEmail, Session checkoutSession)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress("ReViv Plus",
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(new MailboxAddress(contactEmail, contactEmail));

        message.Subject = "Potrebna ručna fiskalizacija za transakciju: " + checkoutSession.Id;

        var templatePath = Path.Combine(Directory.GetCurrentDirectory(), "Templates",
            "FiscalizationReminderEmail.html");

        var html = File.ReadAllText(templatePath);

        html = html.Replace("{{ClientFullName}}", Html(checkoutSession.CustomerDetails?.Name));
        html = html.Replace("{{CheckoutSessionId}}", checkoutSession.Id);
        html = html.Replace("{{OrderDate}}", checkoutSession.Created.ToString("dd.MM.yyyy"));
        html = html.Replace("{{TotalAmount}}", (checkoutSession.AmountTotal / 100m).ToString());
        html = html.Replace("{{Currency}}", checkoutSession.Currency.ToUpper());
        html = html.Replace("{{PaymentStatus}}", Html(checkoutSession.PaymentStatus));
        html = html.Replace("{{PaymentMethod}}", Html(checkoutSession.PaymentMethodCollection));
        
        var address = checkoutSession.CustomerDetails?.Address;
        
        html = html.Replace("{{BillingName}}",
            Html(checkoutSession.CustomerDetails?.Name));

        html = html.Replace("{{BillingLine1}}",
            Html(address?.Line1));

        html = html.Replace("{{BillingLine2}}",
            Html(address?.Line2));

        html = html.Replace("{{BillingPostalCode}}",
            Html(address?.PostalCode));

        html = html.Replace("{{BillingCity}}",
            Html(address?.City));

        html = html.Replace("{{BillingCountry}}",
            Html(address?.Country));
        
        message.Body = new TextPart("html") { Text = html };

        ConnectToMailServer(message);
    }

    public void SendWorkoutsImportFinishedEmail(User user, WorkoutsImportResult result)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(new MailboxAddress(user.UserName, user.Email));

        var failed = result.ErrorMessage is not null;
        var hasFailedRows = result.FailedRows.Count > 0;

        message.Subject = failed
            ? "Uvoz vježbi nije uspio"
            : hasFailedRows
                ? "Uvoz vježbi je završen s greškama"
                : "Uvoz vježbi je završen";

        var templatePath = Path.Combine(Directory.GetCurrentDirectory(), "Templates", "WorkoutsImportEmail.html");

        var html = File.ReadAllText(templatePath);

        string Encode(string? value) => System.Net.WebUtility.HtmlEncode(value ?? string.Empty);

        string IssuesTable(List<WorkoutsImportRowIssue> issues) =>
            "<table class=\"issues\" role=\"presentation\" cellpadding=\"6\" cellspacing=\"0\" width=\"100%\">" +
            "<tr><th>Redak</th><th>Naziv</th><th>Razlog</th></tr>" +
            string.Concat(issues.Select(x =>
                $"<tr><td>{x.RowNumber}</td><td>{Encode(x.Name)}</td><td>{Encode(x.Reason)}</td></tr>")) +
            "</table>";

        string summary;

        if (failed)
        {
            summary = "<p>Nažalost, uvoz vježbi nije uspio i nijedna vježba nije spremljena.</p>" +
                      $"<p>Greška: {Encode(result.ErrorMessage)}</p>" +
                      "<p>Pokušaj ponovno ili se javi administratoru.</p>";
        }
        else
        {
            summary = "<p>Uvoz vježbi iz Excel datoteke je završen. Sve ispravne vježbe su spremljene.</p>" +
                      "<div class=\"credentials\">" +
                      $"<p><span>Spremljeno vježbi:</span> {result.CreatedWorkoutsCount}</p>" +
                      $"<p><span>Novih vrsta vježbi:</span> {result.CreatedWorkoutTypesCount}</p>" +
                      $"<p><span>Nije spremljeno (greške):</span> {result.FailedRows.Count}</p>" +
                      $"<p><span>Preskočeno (duplikati):</span> {result.SkippedRows.Count}</p>" +
                      "</div>";

            if (hasFailedRows)
                summary += "<h3>Vježbe koje nisu spremljene</h3>" +
                           "<p>Ove vježbe možeš ispraviti u priloženoj Excel datoteci " +
                           "(stupac Greska opisuje problem) i ponovno je uvesti.</p>" +
                           IssuesTable(result.FailedRows);

            if (result.SkippedRows.Count > 0)
                summary += "<h3>Preskočeni duplikati</h3>" +
                           "<p>Vježbe s istim nazivom i opisom već postoje, pa nisu ponovno spremljene.</p>" +
                           IssuesTable(result.SkippedRows);
        }

        html = html.Replace("{{Username}}", Encode(user.UserName));

        html = html.Replace("{{Summary}}", summary);

        html = html.Replace("{{WorkoutsLink}}", $"{_configuration["WebAppUrl"]}/admin/workouts");

        var builder = new BodyBuilder { HtmlBody = html };

        if (hasFailedRows)
        {
            using var failedRowsFile = WorkoutsImportExcel.CreateFailedRowsFile(result.FailedRows);

            builder.Attachments.Add("neuspjele-vjezbe.xlsx", failedRowsFile.ToArray(),
                new ContentType("application", "vnd.openxmlformats-officedocument.spreadsheetml.sheet"));
        }

        message.Body = builder.ToMessageBody();

        ConnectToMailServer(message);
    }

    public void SendErrorAlertEmail(string to, string subject, string htmlBody)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(MailboxAddress.Parse(to));

        message.Subject = subject;

        message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

        ConnectToMailServer(message);
    }

    public void SendShopEmail(string to, string subject, string htmlBody, string? replyTo = null,
        (string FileName, byte[] Data, string ContentType)? attachment = null)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress("Apex Performance Shop",
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(MailboxAddress.Parse(to));

        if (!string.IsNullOrEmpty(replyTo))
            message.ReplyTo.Add(MailboxAddress.Parse(replyTo));

        message.Subject = subject;

        var builder = new BodyBuilder { HtmlBody = htmlBody };

        if (attachment is { } file)
            builder.Attachments.Add(file.FileName, file.Data, ContentType.Parse(file.ContentType));

        message.Body = builder.ToMessageBody();

        ConnectToMailServer(message);
    }

    public void SendInquiryEmail(string to, string program, string name, string email, string? phone,
        string message)
    {
        var mail = new MimeMessage();

        mail.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
            _configuration["MailConfiguration:FromAddress"]));

        mail.To.Add(MailboxAddress.Parse(to));
        mail.ReplyTo.Add(new MailboxAddress(name, email));

        mail.Subject = $"Upit: {program} – {name}";

        var templatePath = Path.Combine(Directory.GetCurrentDirectory(), "Templates", "InquiryEmail.html");

        // Everything the visitor typed is encoded: it goes into HTML.
        var html = File.ReadAllText(templatePath)
            .Replace("{{Program}}", WebUtility.HtmlEncode(program))
            .Replace("{{Name}}", WebUtility.HtmlEncode(name))
            .Replace("{{Email}}", WebUtility.HtmlEncode(email))
            .Replace("{{Phone}}", string.IsNullOrEmpty(phone) ? "–" : WebUtility.HtmlEncode(phone))
            .Replace("{{Message}}", WebUtility.HtmlEncode(message));

        mail.Body = new TextPart("html") { Text = html };

        // Not swallowed like the other emails: the visitor is told the inquiry was not sent.
        Send(mail);
    }

    public void SendNewRegistrationEmail(string to, string name, string email, string phone)
    {
        var mail = new MimeMessage();

        mail.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
            _configuration["MailConfiguration:FromAddress"]));

        mail.To.Add(MailboxAddress.Parse(to));
        mail.ReplyTo.Add(new MailboxAddress(name, email));

        mail.Subject = $"Nova registracija – {name}";

        var templatePath = Path.Combine(Directory.GetCurrentDirectory(), "Templates", "NewRegistrationEmail.html");

        // What the visitor typed is encoded: it goes into HTML.
        var html = File.ReadAllText(templatePath)
            .Replace("{{Name}}", WebUtility.HtmlEncode(name))
            .Replace("{{Email}}", WebUtility.HtmlEncode(email))
            .Replace("{{Phone}}", string.IsNullOrEmpty(phone) ? "–" : WebUtility.HtmlEncode(phone))
            .Replace("{{ClientsLink}}", _configuration["WebAppUrl"] + "/admin/clients");

        mail.Body = new TextPart("html") { Text = html };

        // Thrown, so Hangfire retries it when the mail server is down.
        Send(mail);
    }

    /// <summary>
    /// A value for an HTML template. Names and addresses are typed in by clients (profile,
    /// registration, Stripe checkout), so they are encoded: a name like
    /// &lt;a href="..."&gt; would otherwise be a link in an email from the studio.
    /// </summary>
    public void SendInvoiceEmail(Invoice invoice, Features.Invoices.InvoiceSettings settings, byte[] pdf,
        string fileName)
    {
        var message = new MimeMessage();

        message.From.Add(new MailboxAddress(_configuration["MailConfiguration:FromName"],
            _configuration["MailConfiguration:FromAddress"]));

        message.To.Add(new MailboxAddress(invoice.CustomerName, invoice.CustomerEmail));

        message.Subject = "Predračun " + invoice.Number + " – Apex Performance";

        var paymentDetails = (settings.Iban is null ? "" : "IBAN: " + Html(settings.Iban) + "<br>") +
                             "Model i poziv na broj: HR00 " +
                             Html(Features.Invoices.InvoiceNumbering.PaymentReference(invoice.SequenceNumber,
                                 invoice.Year));

        var html =
            "<div style=\"font-family:Arial,Helvetica,sans-serif;color:#1b1f29;max-width:600px;margin:0 auto\">" +
            "<div style=\"border-bottom:3px solid #1f4fd8;padding:16px 0\">" +
            "<img src=\"https://apex-performance.fit/assets/images/logo_light_theme.png\" width=\"110\" alt=\"Apex Performance\" style=\"display:block;border:0\">" +
            "</div>" +
            "<p>Poštovani/a " + Html(invoice.CustomerName) + ",</p>" +
            "<p>u privitku vam šaljemo predračun <b>" + Html(invoice.Number) + "</b> za uslugu " +
            Html(Features.Invoices.InvoicePdf.PlanName(invoice.Plan)) + " u iznosu od <b>" +
            Html(Features.Invoices.InvoicePdf.Money(invoice.Total)) + "</b>, s rokom plaćanja " +
            Features.Invoices.InvoicePdf.Date(invoice.DueDate) + "</p>" +
            "<p>" + paymentDetails + "</p>" +
            "<p>Fiskalizirani račun dobit ćete nakon uplate.</p>" +
            "<p>Pitanja? Samo odgovorite na ovaj e-mail.</p>" +
            "<p style=\"color:#5b6475;font-size:12px;margin-top:32px;border-top:1px solid #e3e7ef;padding-top:12px\">" +
            Html(settings.SellerName) + " · " + Html(settings.SellerAddress) + " · OIB " + Html(settings.SellerOib) +
            "</p></div>";

        var builder = new BodyBuilder { HtmlBody = html };

        builder.Attachments.Add(fileName, pdf, new ContentType("application", "pdf"));

        message.Body = builder.ToMessageBody();

        Send(message);
    }

    public static string Html(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    private void ConnectToMailServer(MimeMessage message)
    {
        try
        {
            Send(message);
            Console.WriteLine("Email sent successfully!");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to send email: {ex.Message}");
        }
    }

    // Sends the message, an error is thrown to the caller.
    private void Send(MimeMessage message)
    {
        using var smtpClient = new SmtpClient();

        smtpClient.Connect(_configuration["MailConfiguration:Host"],
            int.Parse(_configuration["MailConfiguration:Port"]!),
            MailKit.Security.SecureSocketOptions.StartTls);
        smtpClient.Authenticate(_configuration["MailConfiguration:Username"],
            _configuration["MailConfiguration:Password"]);
        smtpClient.Send(message);
        smtpClient.Disconnect(true);
    }
}