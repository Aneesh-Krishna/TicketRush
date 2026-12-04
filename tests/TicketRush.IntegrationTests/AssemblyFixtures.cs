using TicketRush.IntegrationTests.Infrastructure;

// One Postgres container for the whole test run, shared by every test class.
[assembly: AssemblyFixture(typeof(PostgresFixture))]
