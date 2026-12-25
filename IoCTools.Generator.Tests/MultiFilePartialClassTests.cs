namespace IoCTools.Generator.Tests;

/// <summary>
///     A partial class can span more than one file. Each file is its own syntax tree, so field
///     discovery must work for every declaration, not only for the first one.
/// </summary>
public sealed class MultiFilePartialClassTests
{
    #region [InjectConfiguration] fields

    [Fact]
    public void PartialClass_InjectConfigurationFieldsInTwoFiles_ConstructorBindsBoth()
    {
        // Arrange
        const string firstFile = @"
using IoCTools.Abstractions.Annotations;

namespace Test;

[Scoped]
public partial class AppService
{
    [InjectConfiguration(""App:Name"")] private readonly string _name;
}";

        const string secondFile = @"
using IoCTools.Abstractions.Annotations;

namespace Test;

public partial class AppService
{
    [InjectConfiguration(""App:Region"")] private readonly string _region;
}";

        // Act
        var result = SourceGeneratorTestHelper.CompileWithGenerator(firstFile, additionalSources: new[] { secondFile });

        // Assert
        result.HasErrors.Should().BeFalse();
        var constructor = result.GetRequiredConstructorSource("AppService").Content;
        constructor.Should().Contain("GetValue<string>(\"App:Name\")");
        constructor.Should().Contain("GetValue<string>(\"App:Region\")");
    }

    [Fact]
    public void PartialClass_InjectConfigurationFieldOnlyInSecondFile_ConstructorBindsIt()
    {
        // Arrange
        const string firstFile = @"
using IoCTools.Abstractions.Annotations;

namespace Test;

[Scoped]
public partial class AppService { }";

        const string secondFile = @"
using IoCTools.Abstractions.Annotations;

namespace Test;

public partial class AppService
{
    [InjectConfiguration(""App:Name"")] private readonly string _name;
}";

        // Act
        var result = SourceGeneratorTestHelper.CompileWithGenerator(firstFile, additionalSources: new[] { secondFile });

        // Assert
        result.HasErrors.Should().BeFalse();
        result.GetRequiredConstructorSource("AppService").Content.Should()
            .Contain("GetValue<string>(\"App:Name\")");
    }

    #endregion

    #region [Inject] fields

    [Fact]
    public void PartialClass_InjectFieldsInTwoFiles_ConstructorTakesBoth()
    {
        // Arrange
        const string firstFile = @"
using IoCTools.Abstractions.Annotations;

namespace Test;

public interface IRepo { }
public interface IClock { }

[Scoped] public partial class Repo : IRepo { }
[Scoped] public partial class Clock : IClock { }

[Scoped]
public partial class AppService
{
    [Inject] private readonly IRepo _repo;
}";

        const string secondFile = @"
using IoCTools.Abstractions.Annotations;

namespace Test;

public partial class AppService
{
    [Inject] private readonly IClock _clock;
}";

        // Act
        var result = SourceGeneratorTestHelper.CompileWithGenerator(firstFile, additionalSources: new[] { secondFile });

        // Assert
        result.HasErrors.Should().BeFalse();
        result.GetDiagnosticsByCode("IOC997").Should().BeEmpty();
        var constructor = result.GetRequiredConstructorSource("AppService").Content;
        constructor.Should().Contain("IRepo repo");
        constructor.Should().Contain("IClock clock");
    }

    [Fact]
    public void DerivedClass_BaseInjectFieldInOtherFile_ConstructorPassesItToBase()
    {
        // Arrange
        const string firstFile = @"
using IoCTools.Abstractions.Annotations;

namespace Test;

public interface IRepo { }

[Scoped] public partial class Repo : IRepo { }

[Scoped]
public partial class DerivedService : BaseService { }";

        const string secondFile = @"
using IoCTools.Abstractions.Annotations;

namespace Test;

public abstract partial class BaseService
{
    [Inject] protected readonly IRepo _repo;
}";

        // Act
        var result = SourceGeneratorTestHelper.CompileWithGenerator(firstFile, additionalSources: new[] { secondFile });

        // Assert
        result.HasErrors.Should().BeFalse();
        result.GetDiagnosticsByCode("IOC997").Should().BeEmpty();
        var constructor = result.GetRequiredConstructorSource("DerivedService").Content;
        constructor.Should().Contain("IRepo repo");
        constructor.Should().Contain("base(repo)");
    }

    #endregion
}
