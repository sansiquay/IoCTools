namespace IoCTools.Generator.CodeGeneration;

using System.Text;

internal static partial class ServiceRegistrationGenerator
{
    private static List<ConditionalServiceRegistration> DeduplicateConditionalServices(
        List<ConditionalServiceRegistration> conditionalServices)
    {
        var dedup = new Dictionary<string, ConditionalServiceRegistration>();
        foreach (var service in conditionalServices)
        {
            var conditionKey = service.Condition.ToString().Trim();
            if (!string.IsNullOrEmpty(service.Condition.ConfigValue))
                conditionKey =
                    $"config:{service.Condition.ConfigValue!}:{service.Condition.EqualsValue?.Trim()}:{service.Condition.NotEquals?.Trim()}";
            else if (!string.IsNullOrEmpty(service.Condition.Environment))
                conditionKey = $"env:{service.Condition.Environment!.Trim()}";

            var key =
                $"{service.ClassSymbol.ToDisplayString()}|{service.InterfaceSymbol.ToDisplayString()}|{conditionKey}|{service.Lifetime}|{service.UseSharedInstance}|{service.HasConfigurationInjection}";
            if (!dedup.ContainsKey(key)) dedup[key] = service;
        }

        return dedup.Values.ToList();
    }

    private static void GenerateConditionalServiceRegistrations(
        List<ConditionalServiceRegistration> conditionalServices,
        StringBuilder registrations,
        HashSet<string> uniqueNamespaces,
        bool hasConfigurationParameter)
    {
        if (!conditionalServices.Any()) return;

        var finalDedup = new Dictionary<string, ConditionalServiceRegistration>();
        foreach (var service in conditionalServices)
        {
            var conditionCode = service.GenerateConditionCode(hasConfigurationParameter)?.Trim() ?? "";
            var finalKey =
                $"{service.ClassSymbol.ToDisplayString()}|{service.InterfaceSymbol.ToDisplayString()}|{conditionCode}|{service.Lifetime}";
            if (!finalDedup.ContainsKey(finalKey)) finalDedup[finalKey] = service;
        }

        var deduped = finalDedup.Values.ToList();

        var requiresEnvironment = deduped.Any(cs => cs.Condition.RequiresEnvironment);
        var requiresConfiguration = deduped.Any(cs => cs.Condition.RequiresConfiguration);
        if (requiresEnvironment)
        {
            var environmentCode = ConditionalServiceEvaluator.GetEnvironmentDetectionCode();
            registrations.AppendLine($"         {environmentCode}");
        }

        if (requiresConfiguration && !hasConfigurationParameter)
            throw new InvalidOperationException(
                "Conditional services require IConfiguration parameter in extension method.");
        if (requiresEnvironment) registrations.AppendLine();

        var byInterface =
            deduped.GroupBy(cs => cs.InterfaceSymbol?.ToDisplayString() ?? cs.ClassSymbol.ToDisplayString());
        foreach (var interfaceGroup in byInterface)
        {
            var servicesForInterface = interfaceGroup.ToList();
            var isMutuallyExclusive = AreMutuallyExclusiveServices(servicesForInterface);
            if (isMutuallyExclusive)
            {
                var first = true;
                foreach (var service in servicesForInterface)
                {
                    var conditionCode = service.GenerateConditionCode(hasConfigurationParameter);
                    var ifKeyword = first ? "if" : "else if";
                    registrations.AppendLine($"         {ifKeyword} ({conditionCode})");
                    registrations.AppendLine("         {");
                    registrations.Append(GenerateServiceRegistrationCode(service, uniqueNamespaces, "             "));
                    registrations.AppendLine("         }");
                    first = false;
                }
            }
            else
            {
                var uniqueServiceConditions = new Dictionary<string, ConditionalServiceRegistration>();
                foreach (var service in servicesForInterface)
                {
                    var conditionCode = service.GenerateConditionCode(hasConfigurationParameter);
                    var key =
                        $"{conditionCode}|{service.ClassSymbol.ToDisplayString()}|{service.InterfaceSymbol.ToDisplayString()}|{service.Lifetime}";
                    if (!uniqueServiceConditions.ContainsKey(key)) uniqueServiceConditions[key] = service;
                }

                var byCondition = uniqueServiceConditions.Values
                    .GroupBy(s => (s.GenerateConditionCode(hasConfigurationParameter) ?? "").Trim().Replace("  ", " "));
                foreach (var kvp in byCondition)
                {
                    var conditionCode = kvp.Key;
                    var servicesForCondition = kvp.ToList();
                    registrations.AppendLine($"         if ({conditionCode})");
                    registrations.AppendLine("         {");
                    foreach (var service in servicesForCondition)
                        registrations.Append(
                            GenerateServiceRegistrationCode(service, uniqueNamespaces, "             "));
                    registrations.AppendLine("         }");
                }
            }
        }
    }

    private static bool AreMutuallyExclusiveServices(List<ConditionalServiceRegistration> services)
    {
        if (services.Count <= 1) return false;
        var uniqueClasses = services.Select(s => s.ClassSymbol.ToDisplayString()).Distinct().Count();
        if (uniqueClasses <= 1) return false;

        // An if / else-if chain registers the first match only. That is correct only when no two
        // conditions of the group can hold together; else each service needs its own if statement.
        for (var i = 0; i < services.Count; i++)
            for (var j = i + 1; j < services.Count; j++)
                if (!CanNeverHoldTogether(services[i].Condition, services[j].Condition))
                    return false;

        return true;
    }

    private static bool CanNeverHoldTogether(ConditionalServiceCondition first,
        ConditionalServiceCondition second)
    {
        // Two environment lists with no common name
        if (!string.IsNullOrEmpty(first.Environment) && !string.IsNullOrEmpty(second.Environment))
        {
            var firstEnvironments = first.Environment!.Split(',').Select(env => env.Trim()).ToList();
            var hasCommonEnvironment = second.Environment!.Split(',').Select(env => env.Trim())
                .Any(env => firstEnvironments.Contains(env, StringComparer.OrdinalIgnoreCase));
            if (!hasCommonEnvironment) return true;
        }

        if (string.IsNullOrEmpty(first.ConfigValue) ||
            !string.Equals(first.ConfigValue, second.ConfigValue, StringComparison.Ordinal))
            return false;

        // Two different required values of one configuration key
        if (!string.IsNullOrEmpty(first.EqualsValue) && !string.IsNullOrEmpty(second.EqualsValue) &&
            string.IsNullOrEmpty(first.NotEquals) && string.IsNullOrEmpty(second.NotEquals))
            return !string.Equals(first.EqualsValue, second.EqualsValue, StringComparison.OrdinalIgnoreCase);

        // A required value of one configuration key and a fallback that excludes that value
        return RequiresValueThatOtherExcludes(first, second) || RequiresValueThatOtherExcludes(second, first);
    }

    private static bool RequiresValueThatOtherExcludes(ConditionalServiceCondition required,
        ConditionalServiceCondition fallback) =>
        !string.IsNullOrEmpty(required.EqualsValue) && string.IsNullOrEmpty(required.NotEquals) &&
        string.IsNullOrEmpty(fallback.EqualsValue) && !string.IsNullOrEmpty(fallback.NotEquals) &&
        fallback.NotEquals!.Split(',').Select(value => value.Trim())
            .Contains(required.EqualsValue!, StringComparer.OrdinalIgnoreCase);
}
