namespace IoCTools.Generator.Utilities;

internal static class LifetimeUtilities
{
    internal static string? GetServiceLifetimeFromSymbol(INamedTypeSymbol classSymbol,
        string implicitLifetime)
    {
        var (lifetime, _) = GetServiceLifetimeFromSymbolWithSource(classSymbol, implicitLifetime);
        return lifetime;
    }

    /// <summary>
    /// Returns the lifetime at which the class itself is registered, for the validation of its own
    /// dependencies. A hosted service is registered through <c>services.AddHostedService&lt;T&gt;()</c>,
    /// which is a singleton registration whatever lifetime attribute the class carries. Only a hosted
    /// service with [RegisterAs&lt;T&gt;] or [RegisterAsAll] is registered at its declared lifetime.
    /// An abstract or open generic hosted service gets no registration; its dependencies are
    /// validated on the concrete class that inherits them. A hosted service with [SkipRegistration],
    /// or one that the generated registration code cannot access, gets no registration either: the
    /// application registers it, at a lifetime that is not known here.
    /// </summary>
    internal static string? GetRegisteredLifetimeFromSymbol(INamedTypeSymbol classSymbol,
        string implicitLifetime)
    {
        if (!classSymbol.IsAbstract &&
            classSymbol.TypeParameters.Length == 0 &&
            TypeAnalyzer.IsAssignableFromIHostedService(classSymbol) &&
            TypeAnalyzer.IsAccessibleFromGeneratedRegistrationExtension(classSymbol) &&
            !classSymbol.GetAttributes().Any(attr =>
                AttributeTypeChecker.IsAttribute(attr, AttributeTypeChecker.RegisterAsAllAttribute) ||
                AttributeTypeChecker.IsRegisterAsAttribute(attr) ||
                AttributeTypeChecker.IsNonGenericSkipRegistrationAttribute(attr)))
            return "Singleton";

        return GetServiceLifetimeFromSymbol(classSymbol, implicitLifetime);
    }

    /// <summary>
    /// Returns the resolved service lifetime for a symbol along with a flag indicating whether
    /// the lifetime came from an explicit attribute ([Singleton]/[Scoped]/[Transient]) or from
    /// the implicit fallback (no lifetime attribute).
    /// IsImplicit is <c>true</c> when the lifetime equals <paramref name="implicitLifetime"/>
    /// because the symbol carried no lifetime attribute (and no [ConditionalService] lifetime).
    /// </summary>
    internal static (string? Lifetime, bool IsImplicit) GetServiceLifetimeFromSymbolWithSource(
        INamedTypeSymbol classSymbol,
        string implicitLifetime)
    {
        var (hasLifetimeAttribute, _, _, _) = ServiceDiscovery.GetLifetimeAttributes(classSymbol);
        var conditionalAttribute = classSymbol.GetAttributes()
            .FirstOrDefault(attr =>
                attr.AttributeClass?.ToDisplayString() ==
                "IoCTools.Abstractions.Annotations.ConditionalServiceAttribute");
        if (hasLifetimeAttribute)
            return (ServiceDiscovery.GetServiceLifetimeFromAttributes(classSymbol, implicitLifetime), false);
        if (conditionalAttribute?.ConstructorArguments.Length > 1)
        {
            var lifetimeValue = conditionalAttribute.ConstructorArguments[1].Value;
            if (lifetimeValue != null)
            {
                var lifetimeInt = (int)lifetimeValue;
                return lifetimeInt switch
                {
                    0 => (implicitLifetime, true),
                    1 => ("Transient", false),
                    2 => ("Singleton", false),
                    _ => (implicitLifetime, true)
                };
            }
        }

        return (implicitLifetime, true);
    }
}
