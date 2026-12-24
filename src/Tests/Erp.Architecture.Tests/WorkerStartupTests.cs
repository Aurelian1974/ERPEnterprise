extern alias worker;

using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using Erp.Core.Infrastructure.Licensing;
using Erp.Core.Infrastructure.Messaging;
using Erp.Hosting;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using WorkerJobs = worker::Erp.Worker.Jobs.WorkerJobs;

namespace Erp.Architecture.Tests;

/// <summary>
/// Pornirea Erp.Worker in proces, fara baza (R193): Program.cs ruleaza pana la construirea gazdei, serviciile de fundal care nu citesc baza
/// pornesc, iar consumatorii de evenimente, joburile Hangfire si handlerele comenzilor trimise de ele se construiesc din container.
/// Programarea joburilor in Hangfire (HangfireProcessingFactory.Start) scrie in tabelele hangfire din baza si ramane pe testele E2E.
/// Limita: testul ruleaza in mediul Development, deci ramurile din Program.cs care exista numai in productie (configurarea din
/// --instance-dir, cheile Data Protection din baza cu certificatul instalarii, licenta fara regimul de dezvoltare, refuzul unei versiuni
/// fara numar la verificarea schemei) nu sunt verificate.
/// </summary>
public sealed class WorkerStartupTests(WorkerStartupTests.StartedWorker worker) : IClassFixture<WorkerStartupTests.StartedWorker>
{
    [Fact]
    [Trait("Criteriu", "R193")]
    public void Every_background_service_is_either_started_or_listed_as_reading_the_database()
    {
        Assert.True(worker.Unclassified.Count == 0, "Servicii de fundal noi, neclasificate: " + string.Join(", ", worker.Unclassified)
            + ". Daca serviciul citeste baza la pornire, trece-l in StartedWorker.ReadsTheDatabase, cu motivul; altfel in StartsWithoutDatabase.");
        var missing = StartedWorker.ReadsTheDatabase.Keys.Except(worker.NotStarted.Select(n => n.Type)).Select(t => t.Name).ToList();
        Assert.True(missing.Count == 0, "Servicii din StartedWorker.ReadsTheDatabase pe care Erp.Worker nu le mai inregistreaza: " + string.Join(", ", missing));
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public void The_services_left_out_of_the_start_can_still_be_built()
    {
        foreach (var (type, create) in worker.NotStarted)
        {
            Assert.IsType(type, create(worker.Services));
        }

        Assert.Equal(StartedWorker.ReadsTheDatabase.Count, worker.NotStarted.Count);
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public void The_worker_is_built_on_the_unreachable_sql_server()
    {
        using var scope = worker.Services.CreateScope();
        var session = scope.ServiceProvider.GetRequiredService<Erp.Core.Infrastructure.Data.DbSession>();
        Assert.Equal(HostStartupTests.StartedHost.UnreachableSqlServer, session.Connection.DataSource);
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public void Every_registered_event_consumer_can_be_built()
    {
        // Worker-ul nu valideaza containerul la construire (handlerii ecranelor depind de servicii care exista numai in Erp.Host), deci un
        // consumator cu o dependenta lipsa ar pica abia la primul eveniment. Aici se construieste fiecare, in scope-ul lui, ca la livrare.
        var registrations = worker.Services.GetServices<IntegrationEventRegistration>().ToList();
        Assert.True(registrations.Count > 50, $"Prea putini consumatori inregistrati: {registrations.Count}.");

        var broken = new List<string>();
        foreach (var handler in registrations.Select(r => r.HandlerType).Distinct())
        {
            using var scope = worker.Services.CreateScope();
            try
            {
                Assert.IsType(handler, scope.ServiceProvider.GetRequiredService(handler));
            }
            catch (InvalidOperationException ex)
            {
                broken.Add($"{handler.FullName}: {ex.Message}");
            }
        }

        Assert.True(broken.Count == 0, "Consumatori care nu se pot construi:\n" + string.Join("\n", broken));
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public void Every_job_can_be_built()
    {
        // Ca ServiceProviderJobActivator: in scope-ul rularii, din container sau construit cu dependentele din container.
        var jobs = WorkerJobs.All.Select(j => j.Type).Distinct().ToList();
        Assert.True(jobs.Count > 30, $"Prea putine joburi in WorkerJobs.All: {jobs.Count}.");
        Assert.Equal(WorkerJobs.All.Count, WorkerJobs.All.Select(j => j.Id).Distinct(StringComparer.Ordinal).Count());

        var broken = new List<string>();
        foreach (var job in jobs)
        {
            using var scope = worker.Services.CreateScope();
            try
            {
                Assert.IsType(job, ActivatorUtilities.GetServiceOrCreateInstance(scope.ServiceProvider, job));
            }
            catch (InvalidOperationException ex)
            {
                broken.Add($"{job.FullName}: {ex.Message}");
            }
        }

        Assert.True(broken.Count == 0, "Joburi care nu se pot construi:\n" + string.Join("\n", broken));
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public void The_handlers_of_the_commands_sent_by_jobs_and_consumers_can_be_built()
    {
        // Joburile si consumatorii trimit comenzi prin MediatR (ISender luat din scope), iar handlerul se construieste abia la trimitere.
        // Comenzile se afla din cod: orice tip de cerere MediatR creat in ansamblurile joburilor si ale consumatorilor (Erp.Worker si
        // straturile Infrastructure). O comanda creata in alt ansamblu si numai trimisa de aici nu e vazuta.
        var assemblies = WorkerJobs.All.Select(j => j.Type)
            .Concat(worker.Services.GetServices<IntegrationEventRegistration>().Select(r => r.HandlerType))
            .Select(t => t.Assembly).Distinct().ToList();
        var requests = assemblies.SelectMany(ConstructedTypes).Where(t => typeof(IBaseRequest).IsAssignableFrom(t)).Distinct().ToList();
        Assert.True(requests.Count > 20, $"Prea putine comenzi gasite in codul joburilor si al consumatorilor: {requests.Count}.");
        Assert.Contains(requests, r => r.FullName == "Erp.Finance.Application.Accounting.RetryPostingQueue");

        var broken = new List<string>();
        foreach (var request in requests)
        {
            var response = request.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRequest<>))
                ?.GetGenericArguments()[0];
            using var scope = worker.Services.CreateScope();
            try
            {
                Assert.NotNull(scope.ServiceProvider.GetRequiredService(response is null
                    ? typeof(IRequestHandler<>).MakeGenericType(request)
                    : typeof(IRequestHandler<,>).MakeGenericType(request, response)));
                // Pipeline-ul comun (licenta, validare, tranzactie, audit) se construieste la aceeasi trimitere.
                Assert.NotEmpty(scope.ServiceProvider.GetServices(typeof(IPipelineBehavior<,>).MakeGenericType(request, response ?? typeof(Unit))));
            }
            catch (InvalidOperationException ex)
            {
                broken.Add($"{request.FullName}: {ex.Message}");
            }
        }

        Assert.True(broken.Count == 0, "Comenzi trimise din Erp.Worker ale caror handlere nu se pot construi:\n" + string.Join("\n", broken));
    }

    [Fact]
    [Trait("Criteriu", "R193")]
    public void The_processing_services_can_be_built()
    {
        // Ce cere Program.cs dupa construirea gazdei si ce porneste procesarea: procesatorul outbox-ului si fabrica Hangfire (nepornita).
        Assert.NotNull(worker.Services.GetRequiredService<OutboxDispatcher>());
        Assert.NotNull(worker.Services.GetRequiredService<IBackgroundProcessingFactory>());
        Assert.NotNull(worker.Services.GetRequiredService<worker::Erp.Worker.Jobs.LicensedJobFilter>());
    }

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Value);

    /// <summary>Tipurile create cu „new” in codul unui ansamblu (instructiunea newobj), inclusiv in metodele asincrone si in lambda.</summary>
    private static IEnumerable<Type> ConstructedTypes(Assembly assembly)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in assembly.GetTypes())
        {
            foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                if (method.GetMethodBody()?.GetILAsByteArray() is not { } il)
                {
                    continue;
                }

                var typeArguments = type.IsGenericType ? type.GetGenericArguments() : null;
                var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
                for (var i = 0; i < il.Length;)
                {
                    var code = OpCodesByValue[il[i] == 0xFE ? unchecked((short)(0xFE00 | il[i + 1])) : il[i]];
                    i += code.Size;
                    if (code == OpCodes.Newobj && method.Module.ResolveMethod(BitConverter.ToInt32(il, i), typeArguments, methodArguments)?.DeclaringType is { } created)
                    {
                        yield return created;
                    }

                    i += code.OperandType switch
                    {
                        OperandType.InlineNone => 0,
                        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                        OperandType.InlineVar => 2,
                        OperandType.InlineI8 or OperandType.InlineR => 8,
                        OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, i)),
                        _ => 4,
                    };
                }
            }
        }
    }

    private static Assembly WorkerAssembly => typeof(WorkerJobs).Assembly;

    /// <summary>
    /// Erp.Worker construit prin punctul lui de intrare si pornit o data pentru toate testele clasei. Gazda se ia din evenimentele de
    /// diagnostic ale platformei (HostBuilding, HostBuilt), cele folosite si de WebApplicationFactory; Program.cs se opreste dupa construire,
    /// inainte de host.Run().
    /// </summary>
    public sealed class StartedWorker : IAsyncLifetime
    {
        /// <summary>Singurele servicii de fundal care nu pornesc in test, fiindca citesc baza la pornire.</summary>
        public static readonly IReadOnlyDictionary<Type, string> ReadsTheDatabase = new Dictionary<Type, string>
        {
            [typeof(SchemaVersionGuard)] = "citeste core.SchemaVersion la pornire si reincearca la 30 de secunde (10.5)",
            [typeof(LicenseRefresher)] = "citeste licenta din baza la pornire si la fiecare 5 minute (08, 4.1)",
        };

        /// <summary>Serviciile de fundal care pornesc si in test.</summary>
        public static readonly IReadOnlySet<string> StartsWithoutDatabase = new HashSet<string>(StringComparer.Ordinal)
        {
            // Asteapta verificarea schemei inainte de a porni Hangfire si outbox-ul: fara ea (scoasa mai sus) nu porneste nicio procesare.
            typeof(BackgroundProcessingLifecycle).FullName!,
            // Incarcarea cheilor Data Protection, care in Development stau in profilul utilizatorului.
            "Microsoft.AspNetCore.DataProtection.Internal.DataProtectionHostedService",
        };

        /// <summary>Cat are voie sa dureze pornirea serviciilor de fundal ramase (fara cele care citesc baza).</summary>
        public static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(30);

        private static readonly AsyncLocal<StartedWorker?> Building = new();

        private IHost? host;

        public List<(Type Type, Func<IServiceProvider, object> Create)> NotStarted { get; } = [];

        public List<string> Unclassified { get; } = [];

        public IServiceProvider Services => host!.Services;

        public async ValueTask InitializeAsync()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(root.FullName, "Erp.slnx")))
            {
                root = root.Parent ?? throw new InvalidOperationException("Radacina depozitului (Erp.slnx) nu a fost gasita.");
            }

            // Mediul si configurarea de dezvoltare ale Worker-ului (appsettings.Development.json), cu serverul SQL care refuza conexiunea
            // si fara trimiterea jurnalelor la Seq.
            string[] args =
            [
                "--environment=Development",
                "--contentRoot=" + Path.Combine(root.FullName, "src", "Worker", "Erp.Worker"),
                "--Database:Server=" + HostStartupTests.StartedHost.UnreachableSqlServer,
                $"--{Telemetry.EndpointKey}=",
            ];

            using (DiagnosticListener.AllListeners.Subscribe(new Listeners(this)))
            {
                Building.Value = this;
                try
                {
                    WorkerAssembly.EntryPoint!.Invoke(null, [args]);
                }
                catch (TargetInvocationException ex) when (ex.InnerException is HostBuilt)
                {
                }
                finally
                {
                    Building.Value = null;
                }
            }

            if (host is null)
            {
                throw new InvalidOperationException("Erp.Worker s-a incheiat fara sa construiasca gazda.");
            }

            try
            {
                await host.StartAsync().WaitAsync(StartLimit);
            }
            catch (TimeoutException)
            {
                throw new TimeoutException($"Erp.Worker nu a pornit in {StartLimit.TotalSeconds:0} de secunde: un serviciu de fundal ramane blocat in "
                    + "StartAsync (asteapta baza?). Servicii pornite: "
                    + string.Join(", ", host.Services.GetServices<IHostedService>().Select(s => s.GetType().FullName)) + ".");
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (host is not null)
            {
                await host.StopAsync();
                host.Dispose();
            }
        }

        private void OnHostEvent(KeyValuePair<string, object?> hostEvent)
        {
            // Numai gazda construita de apelul de mai sus: alte teste din acelasi proces construiesc gazdele lor in paralel.
            if (Building.Value != this)
            {
                return;
            }

            if (hostEvent is { Key: "HostBuilding", Value: IHostBuilder builder })
            {
                // Scope-urile sunt validate explicit. Validarea la construire ramane oprita, ca in Program.cs: Worker-ul inregistreaza toti
                // handlerii modulelor, iar cei ai ecranelor depind de servicii care exista numai in Erp.Host.
                builder.UseServiceProviderFactory(new DefaultServiceProviderFactory(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = false }));
                builder.ConfigureServices((_, services) =>
                    HostedServiceDescriptors.Classify(services, ReadsTheDatabase, StartsWithoutDatabase, NotStarted, Unclassified));
            }
            else if (hostEvent is { Key: "HostBuilt", Value: IHost built })
            {
                host = built;
                throw new HostBuilt();
            }
        }

        private sealed class HostBuilt : Exception;

        private sealed class Listeners(StartedWorker owner) : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
        {
            public void OnNext(DiagnosticListener value)
            {
                if (value.Name == "Microsoft.Extensions.Hosting")
                {
                    value.Subscribe(this);
                }
            }

            public void OnNext(KeyValuePair<string, object?> value) => owner.OnHostEvent(value);

            public void OnCompleted()
            {
            }

            public void OnError(Exception error)
            {
            }
        }
    }
}
