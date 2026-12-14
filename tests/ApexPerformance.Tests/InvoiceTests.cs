using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Features.Invoices;
using ApexPerformance.API.Features.MembershipProducts;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ApexPerformance.Tests;

/// <summary>
/// Pro forma invoices for Private and Online Coaching (items written by the staff) and
/// Membership (prepared products): numbers "sequence/premise/device" from 1 every year,
/// totals, a coach only for their own clients, sending by e-mail with the PDF attached.
/// Runs the endpoints against an in-memory database.
/// </summary>
public class InvoiceTests
{
    private static readonly string[] Staff = [UserRoles.SuperAdmin, UserRoles.Administrator, UserRoles.Coach];

    public InvoiceTests() => Factory.RegisterTestServices(s => s.AddHttpContextAccessor());

    // Each endpoint gets its own services. Factory.Create would otherwise point the static
    // HttpContext accessor at its context, whose services the next endpoint can't use.
    private static DefaultHttpContext NewContext(Guid? id = null)
    {
        var ctx = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddHttpContextAccessor().AddLogging().BuildServiceProvider()
        };

        if (id is not null)
            ctx.Request.RouteValues["id"] = id.Value.ToString();

        return ctx;
    }

    private static T Make<T>(params object?[] dependencies) where T : class, IEndpoint
        => Factory.Create<T>(NewContext(), dependencies);

    private static T Make<T>(Guid id, params object?[] dependencies) where T : class, IEndpoint
        => Factory.Create<T>(NewContext(id), dependencies);

    private sealed class FakeUser(Guid userId, params string[] roles) : ICurrentUserService
    {
        public Guid UserId { get; } = userId;
        public bool LoggedUserHasRole(string requiredRole) => roles.Contains(requiredRole);
    }

    private static readonly IConfiguration Configuration = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Invoices:BusinessPremise"] = "PP1",
            ["Invoices:Device"] = "2",
            ["Invoices:Iban"] = "HR1210010051863000160"
        })
        .Build();

    private sealed class World
    {
        public required ApexPerformanceContext Context { get; init; }
        public required Client Client { get; init; }
        public required Client OtherClient { get; init; }
        public required Guid CoachUserId { get; init; }
        public required MembershipProduct Product { get; init; }
        public required MembershipProduct InactiveProduct { get; init; }
    }

    private static World CreateWorld(ICurrentUserService user)
    {
        var context = new ApexPerformanceContext(
            new DbContextOptionsBuilder<ApexPerformanceContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options, user);

        Client NewClient(string firstName, string plan) => new()
        {
            Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FirstName = firstName, LastName = "Horvat",
            Email = firstName.ToLower() + "@example.com", Phone = "", Plan = plan
        };

        var client = NewClient("Ana", ClientPlans.OnlineCoaching);
        var otherClient = NewClient("Ivo", ClientPlans.PrivateCoaching);

        var coach = new Coach
        {
            Id = Guid.NewGuid(), UserId = Guid.NewGuid(), FirstName = "Marko", LastName = "Kovač",
            Email = "marko@example.com", Phone = ""
        };

        var product = new MembershipProduct
        {
            Id = Guid.NewGuid(), Name = "Plan treninga 8 tjedana", Price = 49.90m, IsActive = true,
            IncludesTrainingPlan = true
        };
        var inactiveProduct = new MembershipProduct
        {
            Id = Guid.NewGuid(), Name = "Stari plan prehrane", Price = 19m, IsActive = false,
            IncludesNutritionPlan = true
        };

        context.AddRange(client, otherClient, coach, product, inactiveProduct);
        context.CoachClients.Add(new CoachClient { Coach = coach, Client = client });
        context.SaveChanges();

        return new World
        {
            Context = context, Client = client, OtherClient = otherClient, CoachUserId = coach.UserId,
            Product = product, InactiveProduct = inactiveProduct
        };
    }

    private static readonly FakeUser Administrator = new(Guid.NewGuid(), UserRoles.Administrator);

    private static async Task<InvoiceResponse> Create(World world, CreateInvoiceRequest request,
        ICurrentUserService? user = null)
    {
        var endpoint = Make<CreateInvoiceEndpoint>(world.Context, user ?? Administrator, Configuration);
        await endpoint.HandleAsync(request, CancellationToken.None);
        return endpoint.Response;
    }

    private static CreateInvoiceRequest Coaching(Guid clientId, params CreateInvoiceItemRequest[] items)
        => new(clientId, null, null, null, null, items.ToList());

    private static CreateInvoiceItemRequest Item(string description, decimal quantity, decimal unitPrice)
        => new(null, description, quantity, unitPrice);

    [Fact]
    public async Task Coaching_invoice_gets_the_next_number_and_the_total_of_its_items()
    {
        var world = CreateWorld(Administrator);

        var first = await Create(world, Coaching(world.Client.Id, Item("Online coaching, prosinac", 1, 120m)));
        var second = await Create(world, Coaching(world.Client.Id,
            Item("Personalni trening", 4, 35.5m), Item("Konzultacije", 0.5m, 40m)));

        Assert.Equal("1/PP1/2", first.Number);
        Assert.Equal("2/PP1/2", second.Number);
        Assert.Equal(162m, second.Total);
        Assert.Equal(["Personalni trening", "Konzultacije"], second.Items.Select(x => x.Description));
        Assert.Equal(ClientPlans.OnlineCoaching, first.Plan);
        Assert.Equal("ana@example.com", first.CustomerEmail);
        Assert.Equal(InvoiceStatuses.Created, first.Status);
    }

    [Fact]
    public async Task Sequence_starts_from_one_in_a_new_year_and_canceled_numbers_are_not_reused()
    {
        var world = CreateWorld(Administrator);
        var year = InvoiceNumbering.YearOf(DateTimeOffset.UtcNow);

        world.Context.Invoices.Add(new Invoice
        {
            Number = "7/PP1/2", Year = year - 1, SequenceNumber = 7, Plan = ClientPlans.OnlineCoaching,
            CustomerName = "Ana Horvat", CustomerEmail = "ana@example.com"
        });
        world.Context.SaveChanges();

        var first = await Create(world, Coaching(world.Client.Id, Item("Online coaching", 1, 100m)));

        await Make<CancelInvoiceEndpoint>(first.Id, world.Context, Administrator)
            .HandleAsync(CancellationToken.None);

        var second = await Create(world, Coaching(world.Client.Id, Item("Online coaching", 1, 100m)));

        Assert.Equal("1/PP1/2", first.Number);
        Assert.Equal("2/PP1/2", second.Number);
    }

    [Fact]
    public async Task Membership_invoice_takes_the_name_and_price_of_an_active_product()
    {
        var world = CreateWorld(Administrator);

        var invoice = await Create(world, new CreateInvoiceRequest(world.Client.Id, ClientPlans.Membership, null,
            null, null, [new CreateInvoiceItemRequest(world.Product.Id, "ignored", 2, 1m)]));

        Assert.Equal(ClientPlans.Membership, invoice.Plan);
        Assert.Equal("Plan treninga 8 tjedana", invoice.Items.Single().Description);
        Assert.Equal(99.80m, invoice.Total);
        Assert.Equal(world.Product.Id, invoice.Items.Single().MembershipProductId);
    }

    [Theory]
    [InlineData("inactive product")]
    [InlineData("membership without product")]
    [InlineData("coaching with product")]
    public async Task Membership_is_sold_only_as_active_products_and_coaching_only_as_written_items(string error)
    {
        var world = CreateWorld(Administrator);

        var request = error switch
        {
            "inactive product" => new CreateInvoiceRequest(world.Client.Id, ClientPlans.Membership, null, null,
                null, [new CreateInvoiceItemRequest(world.InactiveProduct.Id, null, 1, null)]),
            "membership without product" => new CreateInvoiceRequest(world.Client.Id, ClientPlans.Membership,
                null, null, null, [Item("Plan", 1, 10m)]),
            _ => new CreateInvoiceRequest(world.Client.Id, null, null, null, null,
                [new CreateInvoiceItemRequest(world.Product.Id, null, 1, null)])
        };

        await Assert.ThrowsAsync<ValidationFailureException>(() => Create(world, request));
        Assert.Empty(world.Context.Invoices);
    }

    [Fact]
    public async Task Coach_invoices_only_their_own_clients_and_sees_only_their_invoices()
    {
        var world = CreateWorld(Administrator);
        var coach = new FakeUser(world.CoachUserId, UserRoles.Coach);

        await Create(world, Coaching(world.OtherClient.Id, Item("Personalni trening", 1, 30m)));
        var own = await Create(world, Coaching(world.Client.Id, Item("Online coaching", 1, 100m)), coach);

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            Create(world, Coaching(world.OtherClient.Id, Item("Personalni trening", 1, 30m)), coach));

        var list = Make<GetInvoicesEndpoint>(world.Context, coach);
        await list.HandleAsync(CancellationToken.None);

        Assert.Equal([own.Id], list.Response.Select(x => x.Id));

        var clientRole = new FakeUser(world.Client.UserId, UserRoles.Client);
        var clientList = Make<GetInvoicesEndpoint>(world.Context, clientRole);
        await clientList.HandleAsync(CancellationToken.None);

        Assert.Empty(clientList.Response);
    }

    [Fact]
    public async Task Sending_mails_the_pdf_to_the_client_and_marks_the_invoice_sent()
    {
        var world = CreateWorld(Administrator);
        var invoice = await Create(world, Coaching(world.Client.Id, Item("Online coaching – siječanj", 1, 120m)));

        var (emailService, recorder) = RecordingProxy<IEmailService>.Create();

        var endpoint = Make<SendInvoiceEndpoint>(invoice.Id, world.Context, Administrator, Configuration, emailService);
        await endpoint.HandleAsync(CancellationToken.None);

        var call = Assert.Single(recorder.Calls);
        Assert.Equal(nameof(IEmailService.SendInvoiceEmail), call.Method);
        Assert.Equal("ana@example.com", ((Invoice)call.Arguments[0]!).CustomerEmail);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((byte[])call.Arguments[2]!, 0, 4));
        Assert.Equal("predracun-1-PP1-2.pdf", call.Arguments[3]);

        Assert.Equal(InvoiceStatuses.Sent, endpoint.Response.Status);
        Assert.Equal("ana@example.com", endpoint.Response.SentTo);
    }

    [Fact]
    public async Task Failed_e_mail_is_an_error_and_the_invoice_stays_unsent()
    {
        var world = CreateWorld(Administrator);
        var invoice = await Create(world, Coaching(world.Client.Id, Item("Online coaching", 1, 120m)));

        var (emailService, recorder) = RecordingProxy<IEmailService>.Create();
        recorder.Throw = new InvalidOperationException("SMTP down");

        var endpoint = Make<SendInvoiceEndpoint>(invoice.Id, world.Context, Administrator, Configuration, emailService);

        await Assert.ThrowsAsync<ValidationFailureException>(() => endpoint.HandleAsync(CancellationToken.None));
        Assert.Null(world.Context.Invoices.Single().SentAt);
    }

    [Fact]
    public async Task Canceled_invoice_is_not_sent_and_paid_invoice_is_not_canceled()
    {
        var world = CreateWorld(Administrator);
        var canceled = await Create(world, Coaching(world.Client.Id, Item("Online coaching", 1, 120m)));
        var paid = await Create(world, Coaching(world.Client.Id, Item("Online coaching", 1, 120m)));

        await Make<CancelInvoiceEndpoint>(canceled.Id, world.Context, Administrator).HandleAsync(CancellationToken.None);
        await Make<MarkInvoicePaidEndpoint>(paid.Id, world.Context, Administrator).HandleAsync(CancellationToken.None);

        var (emailService, recorder) = RecordingProxy<IEmailService>.Create();

        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            Make<SendInvoiceEndpoint>(canceled.Id, world.Context, Administrator, Configuration, emailService).HandleAsync(CancellationToken.None));
        await Assert.ThrowsAsync<ValidationFailureException>(() =>
            Make<CancelInvoiceEndpoint>(paid.Id, world.Context, Administrator).HandleAsync(CancellationToken.None));

        Assert.Empty(recorder.Calls);
        Assert.Equal(InvoiceStatuses.Paid,
            InvoiceStatuses.Of(world.Context.Invoices.Single(x => x.Id == paid.Id)));
    }

    [Fact]
    public void Pdf_is_generated_with_croatian_text_and_without_an_iban_configured()
    {
        var invoice = new Invoice
        {
            Number = "3/PP1/1", Year = 2026, SequenceNumber = 3, Plan = ClientPlans.PrivateCoaching,
            CustomerName = "Đurđa Šimić", CustomerEmail = "d@example.com", Note = "Plaćanje do kraja mjeseca.",
            IssuedAt = DateTimeOffset.UtcNow, DueDate = DateTimeOffset.UtcNow.AddDays(8), Total = 70m,
            Items = [new InvoiceItem { Description = "Personalni trening – čučanj", Quantity = 2, UnitPrice = 35m, Amount = 70m }]
        };

        var pdf = InvoicePdf.Generate(invoice,
            InvoiceSettings.From(new ConfigurationBuilder().Build()));

        Assert.True(pdf.Length > 1000);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void Pro_forma_numbers_default_to_their_own_premise_mark_not_the_fiscal_one()
    {
        var settings = InvoiceSettings.From(new ConfigurationBuilder().Build());

        Assert.Equal("7/PP1/1", InvoiceNumbering.Format(7, settings));
    }

    [Theory]
    [InlineData(typeof(CreateInvoiceEndpoint))]
    [InlineData(typeof(GetInvoicesEndpoint))]
    [InlineData(typeof(GetInvoiceEndpoint))]
    [InlineData(typeof(DownloadInvoicePdfEndpoint))]
    [InlineData(typeof(SendInvoiceEndpoint))]
    [InlineData(typeof(MarkInvoicePaidEndpoint))]
    [InlineData(typeof(CancelInvoiceEndpoint))]
    [InlineData(typeof(GetMembershipProductsEndpoint))]
    public void Invoices_are_for_staff_only(Type type)
    {
        var definition = Definition(type);

        Assert.False(definition.AnonymousVerbs?.Length > 0);
        Assert.Equal(Staff.Order(), definition.AllowedRoles!.Order());
    }

    [Theory]
    [InlineData(typeof(CreateMembershipProductEndpoint))]
    [InlineData(typeof(UpdateMembershipProductEndpoint))]
    public void Membership_products_are_changed_by_administrators_only(Type type)
    {
        var definition = Definition(type);

        Assert.False(definition.AnonymousVerbs?.Length > 0);
        Assert.Equal(new[] { UserRoles.Administrator, UserRoles.SuperAdmin }.Order(),
            definition.AllowedRoles!.Order());
    }

    [Fact]
    public void Active_membership_products_are_public()
    {
        Assert.True(Definition(typeof(GetPublicMembershipProductsEndpoint)).AnonymousVerbs?.Length > 0);
    }

    private static EndpointDefinition Definition(Type type)
    {
        var constructor = type.GetConstructors().Single();
        var arguments = constructor.GetParameters().Select(_ => (object?)null).ToArray();

        // Configure() only reads the definition; the dependencies are not used by it.
        var create = typeof(Factory).GetMethods()
            .Single(x => x.Name == nameof(Factory.Create) && x.IsGenericMethod &&
                         x.GetParameters() is [{ ParameterType.IsArray: true }])
            .MakeGenericMethod(type);

        return ((BaseEndpoint)create.Invoke(null, [arguments])!).Definition;
    }
}
