using IoCTools.Generator.Tests;

public class SkipAssignableTypesTests
{
    [Fact]
    public void Default_Skips_AspNetCore_ControllerBase_Registration_But_Generates_Constructor()
    {
        var code = @"
using IoCTools.Abstractions.Annotations;
using Microsoft.Extensions.Logging;
namespace Microsoft.AspNetCore.Mvc { public abstract class ControllerBase { } }

namespace Test
{
    [Scoped]
    public partial class UsersController : Microsoft.AspNetCore.Mvc.ControllerBase
    {
        [Inject] private readonly ILogger<UsersController> _logger;
    }
}
";
        var result = SourceGeneratorTestHelper.CompileWithGenerator(code, analyzerBuildProperties: null);
        result.HasErrors.Should().BeFalse();
        var reg = result.GetServiceRegistrationSource();
        if (reg != null) reg.Content.Should().NotContain("UsersController");
        var ctor = result.GetRequiredConstructorSource("UsersController");
        ctor!.Content.Should().Contain("public UsersController(");
        ctor.Content.Should().Contain("ILogger<UsersController> logger");
    }

    [Fact]
    public void Default_DoesNotSkip_Mediator_RequestHandler()
    {
        var code = @"
using IoCTools.Abstractions.Annotations;
namespace Mediator { public interface IRequestHandler<TReq, TRes> {} }

namespace Test
{
    public class CreateUser {}
    public class CreateResult {}

    [Scoped]
    public partial class CreateUserHandler : Mediator.IRequestHandler<CreateUser, CreateResult> { }
}
";
        var result = SourceGeneratorTestHelper.CompileWithGenerator(code);
        result.HasErrors.Should().BeFalse();
        var reg = result.GetServiceRegistrationSource();
        reg.Should().BeNull("Mediator handlers are skipped for registration");
    }

    [Fact]
    public void Default_DoesNotSkip_MediatR_RequestHandler()
    {
        var code = @"
using IoCTools.Abstractions.Annotations;
namespace MediatR { public interface IRequestHandler<TReq, TRes> {} }

namespace Test
{
    public class CreateUser {}
    public class CreateResult {}

    [Scoped]
    public partial class CreateUserHandler : MediatR.IRequestHandler<CreateUser, CreateResult> { }
}
";
        var result = SourceGeneratorTestHelper.CompileWithGenerator(code);
        result.HasErrors.Should().BeFalse();
        var reg = result.GetServiceRegistrationSource();
        reg.Should().BeNull("Mediator/MediatR handlers are skipped for registration");
    }

    [Theory]
    [InlineData("IRequestHandler")]
    [InlineData("INotificationHandler")]
    [InlineData("IStreamRequestHandler")]
    [InlineData("IPipelineBehavior")]
    public void UserNamespace_IRequestHandler_IsRegistered(string interfaceName)
    {
        // An application interface that shares a simple name with a mediator interface is not a
        // mediator handler. The default skip list names the Mediator and MediatR types only.
        var code = $@"
using IoCTools.Abstractions.Annotations;

namespace App.Messaging {{ public interface {interfaceName}<TReq, TRes> {{ }} }}

namespace Test
{{
    public class CreateUser {{ }}
    public class CreateResult {{ }}

    [Scoped]
    public partial class CreateUserHandler : App.Messaging.{interfaceName}<CreateUser, CreateResult> {{ }}

    [Scoped]
    [DependsOn<App.Messaging.{interfaceName}<CreateUser, CreateResult>>]
    public partial class Consumer {{ }}
}}
";
        var result = SourceGeneratorTestHelper.CompileWithGenerator(code);

        result.HasErrors.Should().BeFalse();
        result.GetDiagnosticsByCode("IOC001").Should().BeEmpty();
        var registration = result.GetRequiredServiceRegistrationSource().Content;
        registration.Should().Contain("global::Test.CreateUserHandler");
        registration.Should().Contain($"global::App.Messaging.{interfaceName}<global::Test.CreateUser, global::Test.CreateResult>");
    }

    [Fact]
    public void Can_Add_Custom_SkipAssignableType_Via_Options()
    {
        var code = @"
using IoCTools.Abstractions.Annotations;
namespace Lib { public abstract class CustomFrameworkBase { } }
namespace Test
{
    public interface IService { }
    [Scoped]
    public partial class Concrete : Lib.CustomFrameworkBase, IService { }
}
";
        code += @"
namespace IoCTools.Generator.Configuration { public static class GeneratorOptions { public const string SkipAssignableTypesAdd = ""Lib.CustomFrameworkBase""; } }
";
        var result = SourceGeneratorTestHelper.CompileWithGenerator(code);
        result.HasErrors.Should().BeFalse();
        var reg = result.GetServiceRegistrationSource();
        if (reg != null) reg.Content.Should().NotContain("Concrete");
    }

    [Fact]
    public void UserNamespaceEndingInMediator_IRequestHandler_IsRegistered()
    {
        // An application with its own mediator types in a namespace that ends in "Mediator" does not
        // use the Mediator package. The default entry Mediator.IRequestHandler`2 is not its interface.
        var code = @"
using IoCTools.Abstractions.Annotations;

namespace App.Mediator { public interface IRequestHandler<TReq, TRes> { } }

namespace Test
{
    public class CreateUser { }
    public class CreateResult { }

    [Scoped]
    public partial class CreateUserHandler : App.Mediator.IRequestHandler<CreateUser, CreateResult> { }
}
";
        var result = SourceGeneratorTestHelper.CompileWithGenerator(code);

        result.HasErrors.Should().BeFalse();
        var registration = result.GetRequiredServiceRegistrationSource().Content;
        registration.Should().Contain("global::Test.CreateUserHandler");
        registration.Should().Contain("global::App.Mediator.IRequestHandler<global::Test.CreateUser, global::Test.CreateResult>");
    }

    [Theory]
    [InlineData("App.Handlers.IHandler`1", false)]
    [InlineData("IHandler`1", false)]
    [InlineData("Handlers.IHandler`1", true)]
    [InlineData("Other.IHandler`1", true)]
    public void Custom_GenericEntryWithArity_MatchesFullNamespaceOrSimpleName(string entry,
        bool expectRegistered)
    {
        // A generic entry is a metadata name: the full namespace with the name and arity, or the name
        // and arity alone. A qualifier that is not the full namespace of the type does not match.
        var code = @"
using IoCTools.Abstractions.Annotations;
namespace App.Handlers { public interface IHandler<T> { } }
namespace Test
{
    public class Message { }
    [Scoped]
    public partial class MessageHandler : App.Handlers.IHandler<Message> { }
}
";
        code += $@"
namespace IoCTools.Generator.Configuration {{ public static class GeneratorOptions {{ public const string SkipAssignableTypesAdd = ""{entry}""; }} }}
";
        var result = SourceGeneratorTestHelper.CompileWithGenerator(code);

        result.HasErrors.Should().BeFalse();
        var registration = result.GetServiceRegistrationSource()?.Content ?? string.Empty;
        if (expectRegistered) registration.Should().Contain("MessageHandler");
        else registration.Should().NotContain("MessageHandler");
    }

    [Fact]
    public void Can_Remove_Default_Skip_For_ControllerBase()
    {
        var code = @"
using IoCTools.Abstractions.Annotations;
using IoCTools.Abstractions.Enumerations;
namespace Microsoft.AspNetCore.Mvc { public abstract class ControllerBase { } }
namespace Test
{
    public interface IService { }
    [Scoped]
    [RegisterAsAll(RegistrationMode.All)]
    public partial class ProductsController : Microsoft.AspNetCore.Mvc.ControllerBase, IService { }
}
";
        code += @"
namespace IoCTools.Generator.Configuration { public static class GeneratorOptions { public const string SkipAssignableTypesRemove = ""Microsoft.AspNetCore.Mvc.ControllerBase""; } }
";
        var result = SourceGeneratorTestHelper.CompileWithGenerator(code);
        result.HasErrors.Should().BeFalse();
        var reg = result.GetServiceRegistrationSource();
        reg!.Content.Should().Contain("ProductsController");
    }

    [Fact]
    public void Default_DoesNotSkip_Mediator_PipelineBehavior()
    {
        var code = @"
using IoCTools.Abstractions.Annotations;
namespace Mediator { public interface IPipelineBehavior<TMsg, TRes> {} public interface IRequest<T> {} public class Ping : IRequest<int> {} }

namespace Test
{
    [Scoped]
    public partial class TimingBehavior : Mediator.IPipelineBehavior<Mediator.IRequest<int>, int> { }
}
";
        var result = SourceGeneratorTestHelper.CompileWithGenerator(code);
        result.HasErrors.Should().BeFalse();
        var reg = result.GetServiceRegistrationSource();
        reg.Should().BeNull("Mediator pipeline behaviors are skipped for registration");
    }

    [Fact]
    public void Exception_List_Bypasses_Skip()
    {
        var code = @"
using IoCTools.Abstractions.Annotations;
using IoCTools.Abstractions.Enumerations;
namespace Microsoft.AspNetCore.Mvc { public abstract class ControllerBase { } }
namespace Test
{
    public interface IService { }
    [Scoped]
    [RegisterAsAll(RegistrationMode.All)]
    public partial class AdminController : Microsoft.AspNetCore.Mvc.ControllerBase, IService { }
}
";
        code += @"
namespace IoCTools.Generator.Configuration { public static class GeneratorOptions { public const string SkipAssignableExceptions = ""Test.AdminController""; } }
";
        var result = SourceGeneratorTestHelper.CompileWithGenerator(code);
        result.HasErrors.Should().BeFalse();
        var reg = result.GetServiceRegistrationSource();
        reg!.Content.Should().Contain("AdminController");
    }

    [Fact]
    public void Glob_AddPattern_Skips_All_Mediator_Types()
    {
        var code = @"
using IoCTools.Abstractions.Annotations;
namespace Mediator { public interface IRequestHandler<TReq, TRes> {} }

namespace Test
{
    public class Cmd {}
    public class Result {}

    [Scoped]
    public partial class CmdHandler : Mediator.IRequestHandler<Cmd, Result> { }
}
";
        code += @"
namespace IoCTools.Generator.Configuration { public static class GeneratorOptions { public const string SkipAssignableTypesAdd = ""Mediator.*""; } }
";
        var result = SourceGeneratorTestHelper.CompileWithGenerator(code);
        result.HasErrors.Should().BeFalse();
        var reg = result.GetServiceRegistrationSource();
        if (reg != null) reg.Content.Should().NotContain("CmdHandler");
    }

    [Fact]
    public void Glob_ExceptionForNamespace_Registers_Controllers_Under_Namespace()
    {
        var code = @"
using IoCTools.Abstractions.Annotations;
using IoCTools.Abstractions.Enumerations;
namespace Microsoft.AspNetCore.Mvc { public abstract class ControllerBase { } }

namespace Test.Controllers
{
    public interface IService { }
    [Scoped]
    [RegisterAsAll(RegistrationMode.All)]
    public partial class AdminController : Microsoft.AspNetCore.Mvc.ControllerBase, IService { }
}

namespace Test.Other
{
    public interface IService { }
    [Scoped]
    [RegisterAsAll(RegistrationMode.All)]
    public partial class OtherController : Microsoft.AspNetCore.Mvc.ControllerBase, IService { }
}
";
        code += @"
namespace IoCTools.Generator.Configuration { public static class GeneratorOptions { public const string SkipAssignableExceptions = ""Test.Controllers.*""; } }
";
        var result = SourceGeneratorTestHelper.CompileWithGenerator(code);
        result.HasErrors.Should().BeFalse();
        var reg = result.GetRequiredServiceRegistrationSource();
        reg!.Content.Should().Contain("AdminController");
        reg.Content.Should().NotContain("OtherController");
    }
}
