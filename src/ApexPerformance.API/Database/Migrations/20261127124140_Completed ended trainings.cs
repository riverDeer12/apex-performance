using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ApexPerformance.API.Database.Migrations
{
    /// <summary>
    /// "End" completes a training, but saving its form afterwards could mark it
    /// as not completed again. Trainings that ended and stayed not completed
    /// are completed, at the time they ended. Their clients' personal records
    /// follow with the next saved training of the client.
    /// </summary>
    public partial class Completedendedtrainings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
            => migrationBuilder.Sql("""
                UPDATE [Trainings]
                SET [IsCompleted] = 1, [CompletedAt] = [EndedAt]
                WHERE [EndedAt] IS NOT NULL AND [IsCompleted] = 0
                """);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Which trainings were completed here is not known; they stay completed.
        }
    }
}
