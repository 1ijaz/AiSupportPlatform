using AiSupport.IntegrationTests.Infrastructure;

// xUnit v3 assembly fixture: ONE ApiFactory (and so one PostgreSQL container) shared by every test
// class that asks for it in its constructor. Starting a container per class would cost seconds each.
[assembly: AssemblyFixture(typeof(ApiFactory))]
