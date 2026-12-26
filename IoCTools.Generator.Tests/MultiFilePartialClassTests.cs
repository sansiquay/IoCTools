namespace IoCTools.Generator.Tests;

using Microsoft.CodeAnalysis.CSharp;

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

    [Fact]
    public void DerivedClass_BaseInjectConfigurationFieldInOtherFile_BaseConstructorBindsIt()
    {
        // Arrange
        const string firstFile = @"
using IoCTools.Abstractions.Annotations;

namespace Test;

[Scoped]
public partial class DerivedService : BaseService { }";

        const string secondFile = @"
using IoCTools.Abstractions.Annotations;

namespace Test;

public abstract partial class BaseService
{
    [InjectConfiguration(""App:Name"")] protected readonly string _name;
}";

        // Act
        var result = SourceGeneratorTestHelper.CompileWithGenerator(firstFile, additionalSources: new[] { secondFile });

        // Assert
        result.HasErrors.Should().BeFalse();
        result.GetDiagnosticsByCode("IOC997").Should().BeEmpty();
        result.GetRequiredConstructorSource("BaseService").Content.Should()
            .Contain("GetValue<string>(\"App:Name\")");
        result.GetRequiredConstructorSource("DerivedService").Content.Should().Contain("base(configuration)");
    }

    [Theory]
    [InlineData("[InjectConfiguration(\"App:Region\")] private readonly string _region;")]
    [InlineData("[Inject] private readonly IRegion _region;")]
    public void PartialClass_NestedClassFieldInSecondFile_StaysOutOfOuterConstructor(string nestedField)
    {
        // Arrange - a field of a nested class belongs to the nested class, not to the outer one
        const string firstFile = @"
using IoCTools.Abstractions.Annotations;

namespace Test;

public interface IRegion { }

[Scoped]
public partial class Region : IRegion { }

[Scoped]
public partial class AppService
{
    [InjectConfiguration(""App:Name"")] private readonly string _name;
}";

        var secondFile = $@"
using IoCTools.Abstractions.Annotations;

namespace Test;

public partial class AppService
{{
    [Scoped]
    public partial class Nested
    {{
        {nestedField}
    }}
}}";

        // Act
        var result = SourceGeneratorTestHelper.CompileWithGenerator(firstFile, additionalSources: new[] { secondFile });

        // Assert
        var constructors = result.GeneratedSources.Where(source => source.Content.Contains("AppService(")).ToList();
        constructors.Should().ContainSingle();
        constructors[0].Content.Should().Contain("_name");
        constructors[0].Content.Should().NotContain("_region");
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

    #region Base class of a referenced project

    [Fact]
    public void DerivedClass_BaseInReferencedCompilation_ConstructorIsGenerated()
    {
        // Arrange - an IDE and a workspace give a project reference as a compilation. The syntax tree
        // of the base class then belongs to that other compilation, which has no semantic model here.
        const string librarySource = @"
namespace Lib;

public class LibraryBase { }";

        var libraryCompilation = CSharpCompilation.Create(
            "Lib",
            new[] { CSharpSyntaxTree.ParseText(librarySource, new CSharpParseOptions(LanguageVersion.Preview)) },
            new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        const string source = @"
using IoCTools.Abstractions.Annotations;

namespace Test;

public interface IRepo { }

[Scoped] public partial class Repo : IRepo { }

[Scoped]
[DependsOn<IRepo>]
public partial class DerivedService : Lib.LibraryBase { }";

        // Act
        var result = SourceGeneratorTestHelper.CompileWithGenerator(source,
            additionalMetadataReferences: new[] { libraryCompilation.ToMetadataReference() });

        // Assert
        result.HasErrors.Should().BeFalse();
        result.GetDiagnosticsByCode("IOC995").Should().BeEmpty();
        result.GetDiagnosticsByCode("IOC997").Should().BeEmpty();
        result.GetRequiredConstructorSource("DerivedService").Content.Should().Contain("IRepo repo");
    }

    #endregion
}
