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

        // An if / else-if chain registers the first match only, so two conditions that can hold
        // together must not share one. The group gets a chain only when each pair of its conditions
        // can share one; else each service gets its own if statement.
        var keysWithSeveralRequiredValues = new HashSet<string>(
            services.Where(s => !string.IsNullOrEmpty(s.Condition.ConfigValue) &&
                                !string.IsNullOrEmpty(s.Condition.EqualsValue))
                .GroupBy(s => s.Condition.ConfigValue!, StringComparer.Ordinal)
                .Where(g => g.Select(s => s.Condition.EqualsValue).Distinct().Count() > 1)
                .Select(g => g.Key),
            StringComparer.Ordinal);
        var hasSeveralEnvironments = services.Select(s => s.Condition.Environment)
            .Where(environment => !string.IsNullOrEmpty(environment))
            .Distinct()
            .Count() > 1;

        for (var i = 0; i < services.Count; i++)
            for (var j = i + 1; j < services.Count; j++)
                if (!CanShareChain(services[i].Condition, services[j].Condition,
                        keysWithSeveralRequiredValues, hasSeveralEnvironments))
                    return false;

        return true;
    }

    private static bool CanShareChain(ConditionalServiceCondition first,
        ConditionalServiceCondition second,
        HashSet<string> keysWithSeveralRequiredValues,
        bool hasSeveralEnvironments)
    {
        // Two environment lists with no common name cannot hold together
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

        // Two different required values of one configuration key cannot hold together
        if (!string.IsNullOrEmpty(first.EqualsValue) && !string.IsNullOrEmpty(second.EqualsValue) &&
            string.IsNullOrEmpty(first.NotEquals) && string.IsNullOrEmpty(second.NotEquals))
            return !string.Equals(first.EqualsValue, second.EqualsValue, StringComparison.OrdinalIgnoreCase);

        // Any other pair of one configuration key (a NotEquals condition, or no required value) keeps
        // the earlier rule: it shares a chain when the key has two or more required values, or when the
        // group has two or more different environments; else each service gets its own if statement.
        // Such a pair can hold together (NotEquals of another value; a value in another letter case,
        // because the emitted NotEquals check is case-sensitive and the Equals check is not). In the
        // chain the first declared wins.
        return hasSeveralEnvironments || keysWithSeveralRequiredValues.Contains(first.ConfigValue!);
    }
}
