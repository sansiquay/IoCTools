namespace IoCTools.Generator.Tests;

using Microsoft.CodeAnalysis.CSharp;


public class HostedServiceLifetimeTests
{
    [Fact]
    public void BackgroundService_NoLifetime_NoDiagnostic()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using IoCTools.Abstractions.Annotations;

namespace Test;

public class Worker : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);
        result.GetDiagnosticsByCode("IOC072").Should().BeEmpty();
        result.GetDiagnosticsByCode("IOC070").Should().BeEmpty();
    }

    [Fact]
    public void HostedService_WithLifetime_WarnsIOC072()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using IoCTools.Abstractions.Annotations;

namespace Test;

[Singleton]
public class Worker : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);
        result.GetDiagnosticsByCode("IOC072").Should().ContainSingle()
            .Which.Severity.Should().Be(DiagnosticSeverity.Warning);
    }

    [Fact]
    public void HostedService_WithAdditionalInterface_RequiresLifetime()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using IoCTools.Abstractions.Annotations;

namespace Test;

public interface IWorkerTelemetry {}

public class Worker : BackgroundService, IWorkerTelemetry
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);
        result.GetDiagnosticsByCode("IOC070").Should().ContainSingle()
            .Which.Severity.Should().Be(DiagnosticSeverity.Warning);
        result.GetDiagnosticsByCode("IOC072").Should().BeEmpty();
    }

    /// <summary>
    ///     Open-generic IHostedService implementer with no IoCTools intent attribute must not be
    ///     auto-registered. Emitting <c>services.AddHostedService&lt;Foo&lt;TContext&gt;&gt;()</c>
    ///     would reference a type parameter that does not exist at the call site (CS0246), since
    ///     <c>AddHostedService&lt;T&gt;()</c> in Microsoft.Extensions.DependencyInjection requires
    ///     a closed type.
    /// </summary>
    [Fact]
    public void OpenGeneric_BackgroundService_NoIoCToolsIntent_NotAutoRegistered()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using System.Threading;
using System.Threading.Tasks;

namespace Test;

public partial class OpenGenericRelayService<TContext> : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        // Either of these compiler errors would mean the broken codegen has returned: an unbound
        // type parameter at the registration site, or a method-arg-inference failure on it.
        result.GetDiagnosticsByCode("CS0246").Should().BeEmpty();
        result.GetDiagnosticsByCode("CS0411").Should().BeEmpty();
        result.HasErrors.Should().BeFalse();

        // Registration source may not be emitted when there are no registerable services in the
        // compilation. If it is, it must not contain an AddHostedService call for the open-generic
        // class in any unbound shape.
        if (result.TryGetServiceRegistrationSource(out var registration))
        {
            registration.Content.Should().NotContain("AddHostedService<global::Test.OpenGenericRelayService");
            registration.Content.Should().NotContain("OpenGenericRelayService<TContext>");
            registration.Content.Should().NotContain("OpenGenericRelayService<>");
        }
    }

    /// <summary>
    ///     Open-generic IHostedService implementer with an explicit lifetime attribute is also
    ///     skipped: the explicit attribute does not change the fundamental constraint that
    ///     <c>AddHostedService&lt;T&gt;</c> requires a closed type. IOC073 (Info) surfaces so the
    ///     omission is observable. IOC072 will also fire (the existing "lifetime is implicit for
    ///     hosted services" warning) — that behavior is unchanged here.
    /// </summary>
    [Fact]
    public void OpenGeneric_BackgroundService_WithExplicitLifetime_StillSkippedAndDiagnoses()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using IoCTools.Abstractions.Annotations;
using System.Threading;
using System.Threading.Tasks;

namespace Test;

[Singleton]
public partial class OpenGenericExplicitLifetime<TContext> : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.GetDiagnosticsByCode("CS0246").Should().BeEmpty();
        result.GetDiagnosticsByCode("CS0411").Should().BeEmpty();
        result.HasErrors.Should().BeFalse();

        var ioc073 = result.GetDiagnosticsByCode("IOC073");
        ioc073.Should().ContainSingle();
        ioc073[0].GetMessage().Should().Contain("OpenGenericExplicitLifetime");
        ioc073[0].Severity.Should().Be(DiagnosticSeverity.Info);

        if (result.TryGetServiceRegistrationSource(out var registration))
        {
            registration.Content.Should().NotContain("AddHostedService<global::Test.OpenGenericExplicitLifetime");
            registration.Content.Should().NotContain("OpenGenericExplicitLifetime<TContext>");
            registration.Content.Should().NotContain("OpenGenericExplicitLifetime<>");
        }
    }

    /// <summary>
    ///     Regression: a closed-generic specialization (subclass that closes the type parameter via
    ///     inheritance) must still auto-register. The open-generic guard targets only the unbound
    ///     base class; closed subclasses are valid <c>AddHostedService&lt;T&gt;</c> arguments.
    /// </summary>
    [Fact]
    public void ClosedGeneric_BackgroundService_StillAutoRegisters()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using System.Threading;
using System.Threading.Tasks;

namespace Test;

public partial class GenericRelayBase<TContext> : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}

public sealed class StringContext { }

public partial class StringRelayService : GenericRelayBase<StringContext>
{
}
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.GetDiagnosticsByCode("CS0246").Should().BeEmpty();
        result.GetDiagnosticsByCode("CS0411").Should().BeEmpty();
        result.HasErrors.Should().BeFalse();

        var registration = result.GetRequiredServiceRegistrationSource();
        registration.Content.Should().Contain("services.AddHostedService<global::Test.StringRelayService>");

        // The open-generic base must still be skipped (no AddHostedService for it).
        registration.Content.Should().NotContain("AddHostedService<global::Test.GenericRelayBase");
    }

    /// <summary>
    ///     Regression: ordinary non-generic IHostedService implementers continue to auto-register.
    ///     Guards against an over-broad change that would suppress all <c>AddHostedService</c>
    ///     calls.
    /// </summary>
    [Fact]
    public void NonGeneric_BackgroundService_AutoRegistersAsHostedService()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using System.Threading;
using System.Threading.Tasks;

namespace Test;

public partial class PlainBackgroundService : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.HasErrors.Should().BeFalse();
        result.GetDiagnosticsByCode("IOC073").Should().BeEmpty();

        var registration = result.GetRequiredServiceRegistrationSource();
        registration.Content.Should().Contain("services.AddHostedService<global::Test.PlainBackgroundService>");
    }

    /// <summary>
    ///     <c>AddHostedService&lt;T&gt;()</c> registers a singleton. A hosted service with no lifetime
    ///     attribute must therefore be validated as a singleton: a scoped dependency is a captive
    ///     dependency and must report IOC012.
    /// </summary>
    [Fact]
    public void BackgroundService_NoLifetime_ScopedDependency_ReportsIOC012()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using IoCTools.Abstractions.Annotations;
using System.Threading;
using System.Threading.Tasks;

namespace Test;

public interface IRepo { }

[Scoped]
public partial class Repo : IRepo { }

[DependsOn<IRepo>]
public partial class Worker : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.HasErrors.Should().BeFalse();
        result.GetRequiredServiceRegistrationSource().Content.Should()
            .Contain("services.AddHostedService<global::Test.Worker>");
        result.GetDiagnosticsByCode("IOC012").Should().ContainSingle()
            .Which.GetMessage().Should().Contain("Worker");
    }

    /// <summary>
    ///     A lifetime attribute on a hosted service with no companion-interface registration does not
    ///     change the emitted <c>AddHostedService&lt;T&gt;()</c> call. The lifetime validation must
    ///     follow the registration, not the attribute.
    /// </summary>
    [Theory]
    [InlineData("Scoped")]
    [InlineData("Transient")]
    [InlineData("Singleton")]
    public void BackgroundService_AnyLifetimeAttribute_ScopedDependency_ReportsIOC012(string lifetimeAttribute)
    {
        var source = $@"
using Microsoft.Extensions.Hosting;
using IoCTools.Abstractions.Annotations;
using System.Threading;
using System.Threading.Tasks;

namespace Test;

public interface IRepo {{ }}

[Scoped]
public partial class Repo : IRepo {{ }}

[{lifetimeAttribute}]
[DependsOn<IRepo>]
public partial class Worker : BackgroundService
{{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}}
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.GetRequiredServiceRegistrationSource().Content.Should()
            .Contain("services.AddHostedService<global::Test.Worker>");
        result.GetDiagnosticsByCode("IOC012").Should().ContainSingle()
            .Which.GetMessage().Should().Contain("Worker");
    }

    /// <summary>
    ///     Regression guard: a hosted service that depends on a singleton has no lifetime violation.
    /// </summary>
    [Fact]
    public void BackgroundService_NoLifetime_SingletonDependency_ReportsNoLifetimeDiagnostic()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using IoCTools.Abstractions.Annotations;
using System.Threading;
using System.Threading.Tasks;

namespace Test;

public interface IClock { }

[Singleton]
public partial class Clock : IClock { }

[DependsOn<IClock>]
public partial class Worker : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.HasErrors.Should().BeFalse();
        result.GetDiagnosticsByCode("IOC012").Should().BeEmpty();
        result.GetDiagnosticsByCode("IOC013").Should().BeEmpty();
    }

    /// <summary>
    ///     A scoped dependency declared on an abstract hosted base class is reported on the concrete
    ///     worker, which is the class that gets the singleton registration. The base class itself
    ///     gets no registration and no lifetime diagnostic.
    /// </summary>
    [Fact]
    public void BackgroundService_ScopedDependencyOnAbstractBase_ReportsIOC012OnConcreteWorkerOnly()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using IoCTools.Abstractions.Annotations;
using System.Threading;
using System.Threading.Tasks;

namespace Test;

public interface IRepo { }

[Scoped]
public partial class Repo : IRepo { }

[DependsOn<IRepo>]
public abstract partial class WorkerBase : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}

public partial class Worker : WorkerBase { }
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.HasErrors.Should().BeFalse();
        result.GetDiagnosticsByCode("IOC012").Should().ContainSingle()
            .Which.GetMessage().Should().Contain("'Worker'");
    }

    /// <summary>
    ///     An open generic hosted service gets no registration (IOC073). A scoped dependency that it
    ///     declares is reported once, on the closed subclass that is registered.
    /// </summary>
    [Fact]
    public void BackgroundService_ScopedDependencyOnOpenGenericBase_ReportsIOC012OnClosedSubclassOnly()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using IoCTools.Abstractions.Annotations;
using System.Threading;
using System.Threading.Tasks;

namespace Test;

public interface IRepo { }

[Scoped]
public partial class Repo : IRepo { }

[DependsOn<IRepo>]
public partial class RelayBase<TContext> : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}

public sealed class StringContext { }

public partial class StringRelay : RelayBase<StringContext> { }
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.HasErrors.Should().BeFalse();
        result.GetDiagnosticsByCode("IOC012").Should().ContainSingle()
            .Which.GetMessage().Should().Contain("'StringRelay'");
    }

    /// <summary>
    ///     Regression guard: a worker with a custom abstract base class and no dependencies has no
    ///     lifetime diagnostic.
    /// </summary>
    [Fact]
    public void BackgroundService_AbstractBaseNoDependencies_ReportsNoLifetimeDiagnostic()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using System.Threading;
using System.Threading.Tasks;

namespace Test;

public abstract partial class WorkerBase : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}

public partial class Worker : WorkerBase { }
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.HasErrors.Should().BeFalse();
        result.GetDiagnosticsByCode("IOC012").Should().BeEmpty();
        result.GetDiagnosticsByCode("IOC015").Should().BeEmpty();
    }

    /// <summary>
    ///     Regression guard: <c>[SkipRegistration]</c> stops the <c>AddHostedService&lt;T&gt;()</c> call.
    ///     The application registers the class, at a lifetime that the generator does not know, so the
    ///     singleton rule does not apply.
    /// </summary>
    [Fact]
    public void BackgroundService_SkipRegistration_ScopedDependency_ReportsNoIOC012()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using IoCTools.Abstractions.Annotations;
using System.Threading;
using System.Threading.Tasks;

namespace Test;

public interface IRepo { }

[Scoped]
public partial class Repo : IRepo { }

[SkipRegistration]
[DependsOn<IRepo>]
public partial class Worker : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.HasErrors.Should().BeFalse();
        result.GetRequiredServiceRegistrationSource().Content.Should().NotContain("AddHostedService");
        result.GetDiagnosticsByCode("IOC012").Should().BeEmpty();
    }

    /// <summary>
    ///     Regression guard: a private nested hosted service gets no <c>AddHostedService&lt;T&gt;()</c>
    ///     call, because the generated registration code cannot access it. The singleton rule does not
    ///     apply to a class that the generator does not register.
    /// </summary>
    [Fact]
    public void BackgroundService_PrivateNested_ScopedDependency_ReportsNoIOC012()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using IoCTools.Abstractions.Annotations;
using System.Threading;
using System.Threading.Tasks;

namespace Test;

public interface IRepo { }

[Scoped]
public partial class Repo : IRepo { }

public partial class Host
{
    [DependsOn<IRepo>]
    private partial class Worker : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
    }
}
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.HasErrors.Should().BeFalse();
        result.GetRequiredServiceRegistrationSource().Content.Should().NotContain("AddHostedService");
        result.GetDiagnosticsByCode("IOC012").Should().BeEmpty();
    }

    /// <summary>
    ///     Regression guard: with <c>[RegisterAs&lt;T&gt;]</c> the concrete class is registered at the
    ///     declared lifetime, so a scoped hosted service with a scoped dependency stays valid.
    /// </summary>
    [Fact]
    public void BackgroundService_ScopedWithRegisterAs_ScopedDependency_ReportsNoIOC012()
    {
        const string source = @"
using Microsoft.Extensions.Hosting;
using IoCTools.Abstractions.Annotations;
using System.Threading;
using System.Threading.Tasks;

namespace Test;

public interface IRepo { }
public interface IWorkerStatus { }

[Scoped]
public partial class Repo : IRepo { }

[Scoped]
[RegisterAs<IWorkerStatus>]
[DependsOn<IRepo>]
public partial class Worker : BackgroundService, IWorkerStatus
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.GetDiagnosticsByCode("IOC012").Should().BeEmpty();
    }

    private const string HostedServiceUsings = @"
using Microsoft.Extensions.Hosting;
using IoCTools.Abstractions.Annotations;
using IoCTools.Abstractions.Enumerations;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
";

    private static string HostedServiceWithDependency(string dependencyType) => $@"
[DependsOn<{dependencyType}>]
public partial class Worker : BackgroundService
{{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}}
";

    /// <summary>
    ///     Regression guard: the application registers these dependencies, at a lifetime that the
    ///     generator does not know. The implicit lifetime is a guess for them. The guess must not become
    ///     an IOC012 error when the hosted service is a singleton only through its registration.
    /// </summary>
    [Theory]
    [InlineData("IEnumerable<IDependency>", "public class Dependency : IDependency { }")]
    [InlineData("IDependency[]", "public class Dependency : IDependency { }")]
    [InlineData("IDependency", "[SkipRegistration] public partial class Dependency : IDependency { }")]
    [InlineData("IEnumerable<IDependency>", "[SkipRegistration] public partial class Dependency : IDependency { }")]
    [InlineData("Dependency", "[SkipRegistration] public partial class Dependency : IDependency { }")]
    [InlineData("IDependency",
        "public abstract partial class DependencyBase : IDependency { } [Singleton] public partial class Dependency : DependencyBase { }")]
    [InlineData("Dependency",
        "public partial class Dependency : BackgroundService { protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask; }")]
    [InlineData("IStore<string>",
        "[Scoped] public partial class IntStore : IStore<int> { } public class StringStore : IStore<string> { }")]
    [InlineData("IStore<string>",
        "[Scoped] public partial class Store<T> : IStore<T> { } [Singleton] public partial class StringStore : IStore<string> { }")]
    [InlineData("IStore<string>",
        "[Scoped] public partial class Store<T> : IStore<T> { } public class StringStore : IStore<string> { }")]
    [InlineData("IDependency",
        "[Scoped] public partial class Fake : IDependency { } [Singleton] public partial class Dependency : IDependency { }")]
    [InlineData("IDependency",
        "[Scoped] public partial class Fake : IDependency { } public class Dependency : IDependency { }")]
    [InlineData("IDependency",
        "[Scoped] [RegisterAs<IOther>] public partial class Dependency : IDependency, IOther { }")]
    [InlineData("IDependency",
        "[Scoped] [RegisterAsAll(RegistrationMode.DirectOnly)] public partial class Dependency : IDependency { }")]
    [InlineData("IDependency",
        "[Scoped] [SkipRegistration<IDependency>] [RegisterAsAll] public partial class Dependency : IDependency, IOther { }")]
    [InlineData("IDependency[]", "[Scoped] public partial class Dependency : IDependency { }")]
    [InlineData("IDependency",
        "[Scoped] public partial class First : IDependency { } [Transient] public partial class Second : IDependency { }")]
    [InlineData("Dependency",
        "[RegisterAs<IDependency>(InstanceSharing.Shared)] public partial class Dependency : IDependency { }")]
    [InlineData("IEnumerable<IStore<string>>",
        "[Scoped] public partial class EntityStore<T> : IStore<T> where T : IOther { } [Singleton] public partial class TextStore : IStore<string> { }")]
    [InlineData("IDependency",
        "public partial class Dependency : IDependency { private partial class Settings { [InjectConfiguration(\"A:B\")] private readonly string _b; } }")]
    public void BackgroundService_DependencyWithUnknownLifetime_ReportsNoIOC012(string dependencyType,
        string dependency)
    {
        var source = HostedServiceUsings + @"
namespace Test;

public interface IDependency { }
public interface IOther { }
public interface IStore<T> { }
" + dependency + HostedServiceWithDependency(dependencyType);

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.GetRequiredServiceRegistrationSource().Content.Should()
            .Contain("services.AddHostedService<global::Test.Worker>");
        result.GetDiagnosticsByCode("IOC012").Should().BeEmpty();
        result.GetDiagnosticsByCode("IOC110").Should().BeEmpty();
    }

    private static MetadataReference BuildLibraryWithIoCToolsReference()
    {
        const string source = @"
using IoCTools.Abstractions.Annotations;

namespace Lib;

public interface IClock { }
public class SystemClock : IClock { }
public interface IStore<T> { }
public class Store<T> : IStore<T> { }
public interface IRepo { }
[Scoped]
public class Repo : IRepo { }
public interface ICache { }
[DependsOn<IClock>]
public partial class Cache : ICache { }
";
        var references = SourceGeneratorTestHelper.GetStandardReferences();
        references.Add(MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("netstandard").Location));
        references.Add(MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime").Location));
        var compilation = CSharpCompilation.Create("Lib",
            new[] { CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview)) },
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        emit.Success.Should().BeTrue(string.Join("\n", emit.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    /// <summary>
    ///     The generator reads the classes of a referenced assembly that uses IoCTools. A class with no
    ///     IoCTools attribute has no known lifetime there; a class with a lifetime attribute has one.
    /// </summary>
    [Theory]
    [InlineData("IClock", 0)]
    [InlineData("SystemClock", 0)]
    [InlineData("IStore<string>", 0)]
    [InlineData("IEnumerable<IClock>", 0)]
    [InlineData("ICache", 0)]
    [InlineData("IRepo", 1)]
    [InlineData("IEnumerable<IRepo>", 1)]
    public void BackgroundService_DependencyOfReferencedAssembly_ReportsKnownLifetimeOnly(string dependencyType,
        int expectedCount)
    {
        var source = "using Lib;" + HostedServiceUsings + @"
namespace Test;
" + HostedServiceWithDependency(dependencyType);

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source,
            additionalMetadataReferences: new[] { BuildLibraryWithIoCToolsReference() });

        result.GetRequiredServiceRegistrationSource().Content.Should()
            .Contain("services.AddHostedService<global::Test.Worker>");
        result.GetDiagnosticsByCode("IOC012").Should().HaveCount(expectedCount);
    }

    /// <summary>
    ///     A dependency that IoCTools registers at the implicit lifetime (Scoped) has a known lifetime.
    /// </summary>
    [Theory]
    [InlineData("IDependency", "public partial class Dependency : IDependency { }")]
    [InlineData("IEnumerable<IDependency>", "public partial class Dependency : IDependency { }")]
    [InlineData("IEnumerable<IDependency>", "[Scoped] public partial class Dependency : IDependency { }")]
    [InlineData("IStore<string>", "[Scoped] public partial class Store<T> : IStore<T> { }")]
    [InlineData("Dependency", "[Scoped] public partial class Dependency : IDependency { }")]
    [InlineData("IDependency", "public interface IWide : IDependency { } [Scoped] public partial class Dependency : IWide { }")]
    [InlineData("IDependency",
        "public abstract partial class DependencyBase : IDependency { } [Scoped] public partial class Dependency : DependencyBase { }")]
    [InlineData("IDependency",
        "[Scoped] public partial class First : IDependency { } [Scoped] public partial class Second : IDependency { }")]
    [InlineData("IStore<Dependency>",
        "public class Dependency { } [Scoped] public partial class Store<T> : IStore<T> where T : class { }")]
    [InlineData("IEnumerable<IDependency>",
        "[Scoped] public partial class First : IDependency { } [Singleton] public partial class Second : IDependency { } public class Third : IDependency { }")]
    [InlineData("IDependency", "[Scoped] [RegisterAs<IDependency>] public partial class Dependency : IDependency { }")]
    [InlineData("IDependency", "[Scoped] [RegisterAsAll] public partial class Dependency : IDependency { }")]
    public void BackgroundService_DependencyRegisteredAsScoped_ReportsIOC012(string dependencyType,
        string dependency)
    {
        var source = HostedServiceUsings + @"
namespace Test;

public interface IDependency { }
public interface IStore<T> { }
" + dependency + HostedServiceWithDependency(dependencyType);

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source);

        result.GetDiagnosticsByCode("IOC012").Should().ContainSingle()
            .Which.GetMessage().Should().Contain("Worker");
    }

    /// <summary>
    ///     Regression guard: IoCTools does not register a class of the skip list. The application does, at a
    ///     lifetime that is not known here.
    /// </summary>
    [Fact]
    public void BackgroundService_DependencyOnSkipList_ReportsNoIOC012()
    {
        var source = HostedServiceUsings + @"
namespace Test;

public interface IPlugin { }
public partial class Plugin : IPlugin { }
" + HostedServiceWithDependency("IPlugin");
        const string options = @"
namespace IoCTools.Generator.Configuration;

public static class GeneratorOptions { public const string SkipAssignableTypesAdd = ""Test.IPlugin""; }
";

        var result = SourceGeneratorTestHelper.CompileWithGenerator(source, additionalSources: new[] { options });

        result.GetRequiredServiceRegistrationSource().Content.Should().NotContain("Plugin>");
        result.GetDiagnosticsByCode("IOC012").Should().BeEmpty();
    }
}
