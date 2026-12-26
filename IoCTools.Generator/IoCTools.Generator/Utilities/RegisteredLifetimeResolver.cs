namespace IoCTools.Generator.Utilities;

/// <summary>
/// Finds the implementations of a dependency whose lifetime is certain, because IoCTools registers them.
/// <see cref="DependencyLifetimeResolver"/> searches wider: it matches by name and gives the implicit
/// lifetime to a class that the application registers by hand. That lifetime is a guess. A hosted
/// service is a singleton through its registration, with no attribute that says so, and a guess must
/// not become an error for it.
/// </summary>
internal static class RegisteredLifetimeResolver
{
    /// <summary>
    /// Returns every class that IoCTools registers for <paramref name="dependencyType"/>. When
    /// <paramref name="requireAll"/> is true and some other class can serve the dependency too, the result
    /// is empty: the application may register that class, and then it is not known which one is resolved.
    /// </summary>
    internal static IReadOnlyList<LifetimeImplCandidate> GetCandidates(
        INamedTypeSymbol dependencyType,
        Dictionary<string, List<INamedTypeSymbol>> allImplementations,
        string implicitLifetime,
        bool requireAll,
        IAssemblySymbol currentAssembly,
        Func<INamedTypeSymbol, bool> isSkippedType)
    {
        var results = new List<LifetimeImplCandidate>();
        var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var implementations in allImplementations.Values)
            foreach (var implementation in implementations)
            {
                if (implementation.IsAbstract || implementation.TypeKind != TypeKind.Class) continue;
                if (!seen.Add(implementation) || !CanServe(implementation, dependencyType)) continue;

                // The container leaves an open generic class out of an IEnumerable<T> when its constraints fail
                if (!requireAll && implementation.TypeParameters.Any(HasConstraint)) continue;

                if (!IsRegisteredFor(implementation, dependencyType, currentAssembly) ||
                    isSkippedType(implementation))
                {
                    if (requireAll) return Array.Empty<LifetimeImplCandidate>();
                    continue;
                }

                var (lifetime, isImplicit) =
                    LifetimeUtilities.GetServiceLifetimeFromSymbolWithSource(implementation, implicitLifetime);
                if (lifetime != null)
                    results.Add(new LifetimeImplCandidate(
                        TypeNameUtilities.FormatTypeNameForDiagnostic(implementation), lifetime, isImplicit));
            }

        results.Sort(static (a, b) => string.CompareOrdinal(a.ImplName, b.ImplName));
        return results;
    }

    /// <summary>
    /// The container resolves the dependency with the class itself, with a class that implements the
    /// interface, or with an open generic class that passes its type parameters on in the same order.
    /// </summary>
    private static bool CanServe(INamedTypeSymbol implementation, INamedTypeSymbol dependencyType)
    {
        if (IsOrOpens(implementation, dependencyType)) return true;
        foreach (var candidate in implementation.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(candidate, dependencyType)) return true;
            if (implementation.IsGenericType && dependencyType.IsGenericType &&
                SymbolEqualityComparer.Default.Equals(candidate.ConstructedFrom, dependencyType.ConstructedFrom) &&
                candidate.TypeArguments.Length == implementation.TypeArguments.Length &&
                candidate.TypeArguments.Zip(implementation.TypeArguments, SymbolEqualityComparer.Default.Equals)
                    .All(isSame => isSame))
                return true;
        }

        return false;
    }

    private static bool HasConstraint(ITypeParameterSymbol parameter) =>
        parameter.ConstraintTypes.Length > 0 || parameter.HasReferenceTypeConstraint ||
        parameter.HasValueTypeConstraint || parameter.HasNotNullConstraint || parameter.HasConstructorConstraint;

    private static bool IsOrOpens(INamedTypeSymbol type, INamedTypeSymbol dependencyType) =>
        SymbolEqualityComparer.Default.Equals(type, dependencyType) ||
        (type.IsGenericType && SymbolEqualityComparer.Default.Equals(type, dependencyType.ConstructedFrom));

    private static bool IsRegisteredFor(INamedTypeSymbol implementation,
        INamedTypeSymbol dependencyType,
        IAssemblySymbol currentAssembly)
    {
        var attributes = implementation.GetAttributes();
        if (attributes.Any(attr =>
                AttributeTypeChecker.IsNonGenericSkipRegistrationAttribute(attr) ||
                AttributeTypeChecker.IsGenericSkipRegistrationAttribute(attr) ||
                AttributeTypeChecker.IsAttribute(attr, AttributeTypeChecker.ExternalServiceAttribute)))
            return false;

        var registerAs = attributes.Where(AttributeTypeChecker.IsRegisterAsAttribute).ToList();
        var registerAsAll = attributes.FirstOrDefault(attr =>
            AttributeTypeChecker.IsAttribute(attr, AttributeTypeChecker.RegisterAsAllAttribute));

        // AddHostedService<T>() does not register T itself, nor its other interfaces
        if (registerAs.Count == 0 && registerAsAll == null &&
            TypeAnalyzer.IsAssignableFromIHostedService(implementation))
            return false;

        // [RegisterAs<T>] registers the named interfaces only, and the class itself for certain only when
        // the class has a lifetime attribute (with a shared instance the application registers the class)
        var (hasLifetimeAttribute, _, _, _) = ServiceDiscovery.GetLifetimeAttributes(implementation);
        if (registerAs.Count > 0 &&
            !(hasLifetimeAttribute && IsOrOpens(implementation, dependencyType)) &&
            !registerAs.Any(attr => attr.AttributeClass!.TypeArguments
                .Any(type => SymbolEqualityComparer.Default.Equals(type, dependencyType))))
            return false;

        // [RegisterAsAll] in another mode than All (1) leaves out the class or its interfaces
        if (registerAsAll is { ConstructorArguments.Length: > 0 } &&
            registerAsAll.ConstructorArguments[0].Value is not 1)
            return false;

        // A referenced assembly can have another implicit lifetime, so only a lifetime attribute counts
        if (!SymbolEqualityComparer.Default.Equals(implementation.ContainingAssembly, currentAssembly))
            return hasLifetimeAttribute;

        if (!TypeAnalyzer.IsAccessibleFromGeneratedRegistrationExtension(implementation)) return false;

        // The registration also finds the configuration fields of a nested class; such a class is
        // registered for certain only when it has a lifetime attribute
        return hasLifetimeAttribute ||
               (!ServiceDiscovery.HasInjectConfigurationFieldsAcrossPartialClasses(implementation) &&
                DependencyLifetimeResolver.IsRegisteredService(implementation));
    }
}
