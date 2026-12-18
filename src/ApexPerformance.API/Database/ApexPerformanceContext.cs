using ApexPerformance.API.Constants;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Database.Entities.Abstract;
using ApexPerformance.API.Database.Entities.Catalog;
using ApexPerformance.API.Services;
using ApexPerformance.API.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Database;

public class ApexPerformanceContext : DbContext
{
    private readonly ICurrentUserService _currentUserService;

    public ApexPerformanceContext(DbContextOptions<ApexPerformanceContext> options,
        ICurrentUserService currentUserService)
        : base(options)
    {
        _currentUserService = currentUserService;
    }

    public DbSet<Administrator> Administrators { get; set; }
    public DbSet<Appointment> Appointments { get; set; }
    public DbSet<AppointmentStatus> AppointmentStatuses { get; set; }
    public DbSet<AppointmentRequest> AppointmentRequests { get; set; }
    public DbSet<AppointmentRequestStatus> AppointmentRequestStatuses { get; set; }
    public DbSet<AppointmentRequestType> AppointmentRequestTypes { get; set; }
    public DbSet<AppointmentType> AppointmentTypes { get; set; }
    public DbSet<BodyMeasurement> BodyMeasurements { get; set; }
    public DbSet<Client> Clients { get; set; }
    public DbSet<ClientAppointment> ClientAppointments { get; set; }
    public DbSet<ClientRecurringAppointment> ClientRecurringAppointments { get; set; }
    public DbSet<Coach> Coaches { get; set; }
    public DbSet<CoachAppointment> CoachAppointments { get; set; }
    public DbSet<CoachClient> CoachClients { get; set; }
    public DbSet<CoachTimeSlot> CoachTimeSlots { get; set; }
    
    public DbSet<DeviceToken> DeviceTokens { get; set; }
    public DbSet<LiveActivityToken> LiveActivityTokens { get; set; }
    public DbSet<FunctionalMovementScreen> FunctionalMovementScreens { get; set; }
    
    public DbSet<Ingredient> Ingredients { get; set; }
    
    public DbSet<MeasurementUnit> MeasurementUnits { get; set; }
    
    public DbSet<Payment> Payments { get; set; }
    
    public DbSet<PaymentProduct> PaymentProducts { get; set; }
    
    public DbSet<PaymentStatus> PaymentStatuses { get; set; }
    
    public DbSet<PaymentType> PaymentTypes { get; set; }
    public DbSet<Permission> Permissions { get; set; }
    public DbSet<Product> Products { get; set; }
    
    public DbSet<ProductImage> ProductImages { get; set; }
    
    public DbSet<Recipe> Recipes { get; set; }
    public DbSet<RecipeIngredient> RecipeIngredients { get; set; }
    public DbSet<RecurringAppointment> RecurringAppointments { get; set; }
    public DbSet<Role> Roles { get; set; }
    public DbSet<RolePermission> RolePermissions { get; set; }
    public DbSet<TimeSlot> TimeSlots { get; set; }
    public DbSet<Training> Trainings { get; set; }
    public DbSet<ClientGoal> ClientGoals { get; set; }
    public DbSet<MonthlyReview> MonthlyReviews { get; set; }
    public DbSet<TrainingExercise> TrainingExercises { get; set; }
    public DbSet<TrainingExerciseSet> TrainingExerciseSets { get; set; }
    public DbSet<TrainingTemplate> TrainingTemplates { get; set; }
    public DbSet<TrainingTemplateExercise> TrainingTemplateExercises { get; set; }
    public DbSet<TrainingTemplateExerciseSet> TrainingTemplateExerciseSets { get; set; }
    public DbSet<PersonalRecord> PersonalRecords { get; set; }
    public DbSet<PriceListFile> PriceListFiles { get; set; }
    public DbSet<PriceListProduct> PriceListProducts { get; set; }
    public DbSet<User> Users { get; set; }
    public DbSet<UserRole> UserRoles { get; set; }
    
    public DbSet<Workout> Workouts { get; set; }
    
    public DbSet<WorkoutType> WorkoutTypes { get; set; }
    
    public DbSet<WorkoutWorkoutType> WorkoutWorkoutTypes { get; set; }

    public DbSet<UserSession> UserSessions { get; set; }

    public DbSet<AppointmentLocation> AppointmentLocations { get; set; }

    public DbSet<UserProfilePicture> UserProfilePictures { get; set; }

    public DbSet<AuditLog> AuditLogs { get; set; }

    public DbSet<ChatConversation> ChatConversations { get; set; }

    public DbSet<ChatMessage> ChatMessages { get; set; }

    public DbSet<ChatAttachment> ChatAttachments { get; set; }

    public DbSet<UserNotification> UserNotifications { get; set; }

    public DbSet<RulesAcceptance> RulesAcceptances { get; set; }

    public DbSet<ShopProduct> ShopProducts { get; set; }

    public DbSet<ShopProductVariant> ShopProductVariants { get; set; }

    public DbSet<ShopProductImage> ShopProductImages { get; set; }

    public DbSet<ShopOrder> ShopOrders { get; set; }

    public DbSet<ShopOrderItem> ShopOrderItems { get; set; }

    public DbSet<ShopPromoCode> ShopPromoCodes { get; set; }

    public DbSet<ShopPromoCodeProduct> ShopPromoCodeProducts { get; set; }

    public DbSet<ShopStockMovement> ShopStockMovements { get; set; }

    public DbSet<ShopStripeEvent> ShopStripeEvents { get; set; }

    public DbSet<ShopConfig> ShopConfigs { get; set; }

    public DbSet<ShopStockAlert> ShopStockAlerts { get; set; }

    public DbSet<ShopVisitDay> ShopVisitDays { get; set; }

    public DbSet<ShopFavorite> ShopFavorites { get; set; }

    public DbSet<TrainingPriceListFile> TrainingPriceListFiles { get; set; }

    public DbSet<FavoriteWorkout> FavoriteWorkouts { get; set; }

    public DbSet<ExternalActivity> ExternalActivities { get; set; }

    public DbSet<Invoice> Invoices { get; set; }

    public DbSet<InvoiceItem> InvoiceItems { get; set; }

    public DbSet<MembershipProduct> MembershipProducts { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(Program).Assembly);

        base.OnModelCreating(modelBuilder);
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = new())
    {
        var entries = ChangeTracker
            .Entries()
            .Where(e => e is
            {
                Entity: BaseEntity, State: EntityState.Added or
                EntityState.Modified or
                EntityState.Deleted
            });

        // Background jobs have no logged user,
        // in that case audit values set on entity are kept.
        var currentUserId = _currentUserService.UserId;

        foreach (var entry in entries)
        {
            var entity = (BaseEntity)entry.Entity;

            switch (entry.State)
            {
                case EntityState.Added:
                    entity.CreatedAt = DateTimeOffset.UtcNow;
                    if (currentUserId != Guid.Empty) entity.CreatedBy = currentUserId;
                    break;
                case EntityState.Detached:
                case EntityState.Unchanged:
                case EntityState.Modified:
                case EntityState.Deleted:
                    break;
                default:
                    throw new Exception(ErrorCodes.SavingError);
            }

            entity.UpdatedAt = DateTimeOffset.UtcNow;
            if (currentUserId != Guid.Empty) entity.UpdatedBy = currentUserId;
        }

        // Changes are collected before saving and written after it,
        // when ids of new entities are known.
        var auditEntries = AuditTrail.Collect(ChangeTracker);

        var result = await base.SaveChangesAsync(cancellationToken);

        if (auditEntries.Count > 0)
            await SaveAuditLogs(auditEntries, currentUserId, cancellationToken);

        return result;
    }

    /// <summary>
    /// Failing to write the change history must not fail the request,
    /// the changes themselves are already saved.
    /// </summary>
    private async Task SaveAuditLogs(List<AuditTrail.PendingEntry> auditEntries, Guid currentUserId,
        CancellationToken cancellationToken)
    {
        var auditLogs = AuditTrail.ToAuditLogs(auditEntries, currentUserId);

        try
        {
            AuditLogs.AddRange(auditLogs);
            await base.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Saving audit logs failed: {ex.Message}");

            foreach (var auditLog in auditLogs)
                Entry(auditLog).State = EntityState.Detached;
        }
    }
}