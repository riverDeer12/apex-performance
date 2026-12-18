using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Database.Entities.Catalog;
using ApexPerformance.API.Features.Payments;
using ApexPerformance.API.Features.Workouts;
using Stripe.Checkout;

namespace ApexPerformance.API.Services.Interfaces;

public interface IEmailService
{
    /// <summary>
    /// Send email/emails to client email/emails
    /// when a new appointment is arranged.
    /// </summary>
    /// <param name="clients">Clients that need to get notification
    /// about a new appointment.</param>
    /// <param name="appointment">Appointment that needs to be sent.</param>
    /// <param name="timeSlot">Appointment time slot.</param>
    /// <returns></returns>
    void SendAppointmentStatus(List<Client> clients, Appointment appointment, TimeSlot timeSlot);

    /// <summary>
    /// Send email to coach for new
    /// appointment request.
    /// </summary>
    /// <param name="coaches">Coaches that need to get email notification.</param>
    /// <param name="clients">Clients that need to get email notification.</param>
    /// <param name="appointment">Appointment from request.</param>
    /// <param name="timeSlot">Appointment time slot.</param>
    /// <returns></returns>
    void SendAppointmentRequestEmail(List<Coach> coaches, List<Client> clients, Appointment appointment,
        TimeSlot timeSlot);

    /// <summary>
    /// Send email to user for resetting
    /// the password. It contains a link with
    /// which the user is redirected to the page for setting a
    ///  new password.
    /// </summary>
    /// <param name="user">User that needs to reset email.</param>
    /// <param name="token">Value of JWT token.</param>
    /// <returns></returns>
    void SendForgotPasswordEmail(User user, string token);

    /// <summary>
    /// Send a welcome email to a newly self-registered
    /// user with a link to set their own password.
    /// </summary>
    /// <param name="user">User that just registered.</param>
    /// <param name="token">Value of short-lived JWT token.</param>
    void SendWelcomeEmail(User user, string token);

    /// <summary>
    /// Send email to user, so it is
    /// notified about changing password.
    /// </summary>
    /// <param name="user">User that needs to reset email.</param>
    /// <returns></returns>
    void SendResetPasswordEmail(User user);

    /// <summary>
    /// Send email with notification
    /// when a new user is registered in the system.
    /// </summary>
    /// <param name="user">User account that needs to set a password.</param>
    /// <param name="setPasswordToken">Token used in the set password link.</param>
    /// <param name="linkValidHours">How long the link is valid, shown in the email.</param>
    void SendCredentialsEmail(User user, string setPasswordToken, int linkValidHours);

    /// <summary>
    /// Send email to coaches which are connected to this
    /// appointment about client's request for cancellation.
    /// </summary>
    /// <param name="client">Client that sends cancellation request.</param>
    /// <param name="appointment">Appointment that client wants to cancel.</param>
    void SendCancelationRequest(Client client, Appointment appointment);    
    
    /// <summary>
    /// Send email to coaches which are connected to this
    /// appointment about client's request for joining another appointment.
    /// </summary>
    /// <param name="client">Client that sends join request.</param>
    /// <param name="appointment">Appointment that client wants to join.</param>
    void SendJoinRequest(Client client, Appointment appointment);

    /// <summary>
    /// Send email with appointments
    /// schedule for next week.
    /// </summary>
    /// <param name="client">Client that needs to get email.</param>
    /// <param name="schedule">HTML that represents schedule with appointments.</param>
    void SendWeekAppointmentsSchedule(Client client, string schedule);
    
    /// <summary>
    /// Send email as alert
    /// for low credits.
    /// </summary>
    /// <param name="client">Client that needs to get email.</param>
    void SendLowCreditsAlertEmail(Client client);
    
    /// <summary>
    /// Send email as alert
    /// for no credits available.
    /// </summary>
    /// <param name="client">Client that needs to get email.</param>
    void SendNoCreditsEmail(Client client);

    /// <summary>
    /// Send email as notification
    /// for new client that is joining existing one.
    /// </summary>
    /// <param name="appointment">Selected appointment</param>
    /// <param name="appointmentClients">Existing clients</param>
    /// <param name="joiningClient">New client that is joining selected appointment</param>
    void SendJoinedAppointmentEmail(Appointment appointment, List<Client> appointmentClients, 
        Client joiningClient);

    
    /// <summary>
    /// Send email with pdf label for
    /// labeling for BoxNow Delivery.
    /// </summary>
    /// <param name="contactEmail">Contact Email.</param>
    /// <param name="parcelNumber">Number of BoxNow Parcel.</param>
    /// <param name="pdfLabelStream">PDF Stream that will be sent as attachment.</param>
    void SendBoxNowPdfLabel(string contactEmail, string parcelNumber, Stream pdfLabelStream);

    /// <summary>
    /// Send email for fiscalization reminder.
    /// For users that selected billing address outside EU.
    /// </summary>
    /// <param name="contactEmail"></param>
    /// <param name="checkoutSession"></param>
    void SendFiscalizationReminderEmail(string contactEmail, Session checkoutSession);

    /// <summary>
    /// Send email to user that started workouts
    /// import when background import is finished.
    /// </summary>
    /// <param name="user">User that started the import.</param>
    /// <param name="result">Import result or error message.</param>
    void SendWorkoutsImportFinishedEmail(User user, WorkoutsImportResult result);

    /// <summary>
    /// Send an alert about errors in the application
    /// logs, a failed backup or a reported chat to the administrator.
    /// </summary>
    /// <param name="to">Email address that gets the alert.</param>
    /// <param name="subject">Subject of the email.</param>
    /// <param name="htmlBody">HTML with the list of errors.</param>
    void SendErrorAlertEmail(string to, string subject, string htmlBody);

    /// <summary>
    /// Send an email of the webshop: an order confirmation to the customer,
    /// a new order or a BoxNow label to the shop.
    /// </summary>
    /// <param name="to">Email address of the customer or the shop.</param>
    /// <param name="subject">Subject of the email.</param>
    /// <param name="htmlBody">HTML of the email.</param>
    /// <param name="replyTo">Address replies go to, the shop's for customers.</param>
    /// <param name="attachment">Optional file, e.g. the BoxNow label PDF.</param>
    void SendShopEmail(string to, string subject, string htmlBody, string? replyTo = null,
        (string FileName, byte[] Data, string ContentType)? attachment = null);

    /// <summary>
    /// Send an inquiry for online or private coaching from the landing page to the studio.
    /// Replying answers the visitor.
    /// </summary>
    /// <param name="to">Email address of the studio.</param>
    /// <param name="program">Name of the program, e.g. "Private coaching".</param>
    /// <param name="name">Name of the visitor.</param>
    /// <param name="email">Email address of the visitor, the reply goes there.</param>
    /// <param name="phone">Phone of the visitor, if given.</param>
    /// <param name="message">Message of the visitor.</param>
    void SendInquiryEmail(string to, string program, string name, string email, string? phone, string message);

    // To the studio: a client registered on the web and has no coach yet.
    void SendNewRegistrationEmail(string to, string name, string email, string phone);

    /// <summary>
    /// Send alert email when the ReViv Plus
    /// price list was not published on time.
    /// </summary>
    /// <param name="contactEmail">Contact Email.</param>
    /// <param name="alertMessage">What went wrong.</param>
    void SendPriceListAlertEmail(string contactEmail, string alertMessage);

    // To the developer: the daily price list of the training packages was not published on time.
    void SendTrainingPriceListAlertEmail(string contactEmail, string alertMessage);

    /// <summary>
    /// Sends a pro forma invoice to the customer with its PDF attached.
    /// An error is thrown to the caller when sending fails.
    /// </summary>
    void SendInvoiceEmail(Database.Entities.Invoice invoice, Features.Invoices.InvoiceSettings settings, byte[] pdf,
        string fileName);
}
