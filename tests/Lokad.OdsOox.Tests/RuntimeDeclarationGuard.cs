using System.Reflection;

namespace Lokad.OdsOox.Tests;

// The source analyzer checks API operations. Inspect declared types separately: unused fields,
// return types and generic arguments need not produce a source operation for that analyzer.
internal static class RuntimeDeclarationGuard
{
    public static IReadOnlyList<string> Check(IEnumerable<Type> types)
    {
        var symbols = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "runtime-policy", "BannedSymbols.txt"))
            .Select(line => line.Split(';')[0].Trim()).ToArray();
        var banned = symbols.Where(s => s.StartsWith("T:", StringComparison.Ordinal)).Select(s => s[2..]).ToHashSet(StringComparer.Ordinal);
        var namespaces = symbols.Where(s => s.StartsWith("N:", StringComparison.Ordinal)).Select(s => s[2..]).ToArray();
        var errors = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            var owner = type.ToString();
            Inspect(type, owner, []);
            if (type.IsImport) { errors.Add(owner + ": COM import."); }
            Attributes(type.GetCustomAttributesData(), owner);
            if (type.BaseType is { } parent) { Inspect(parent, owner, []); }
            foreach (var contract in type.GetInterfaces()) { Inspect(contract, owner, []); }
            foreach (var field in type.GetFields(Declared)) { Inspect(field.FieldType, owner + "." + field.Name, []); Attributes(field.GetCustomAttributesData(), owner + "." + field.Name); }
            foreach (var method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
            {
                var member = owner + "." + method.Name;
                Attributes(method.GetCustomAttributesData(), member);
                if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0) { errors.Add(member + ": native import."); }
                foreach (var parameter in method.GetParameters()) { Inspect(parameter.ParameterType, member, []); Attributes(parameter.GetCustomAttributesData(), member); }
                if (method is MethodInfo function) { Inspect(function.ReturnType, member, []); Attributes(function.ReturnParameter.GetCustomAttributesData(), member); }
                if (method.IsGenericMethod) { foreach (var argument in method.GetGenericArguments()) { Inspect(argument, member, []); } }
                if (method.GetMethodBody() is { } body) { foreach (var local in body.LocalVariables) { Inspect(local.LocalType, member, []); } }
            }
        }
        return errors.ToArray();

        void Attributes(IList<CustomAttributeData> attributes, string owner)
        { foreach (var attribute in attributes) { Inspect(attribute.AttributeType, owner, []); } }

        void Inspect(Type type, string owner, HashSet<Type> visited)
        {
            if (!visited.Add(type)) { return; }
            if (type.IsPointer || type.IsFunctionPointer) { errors.Add(owner + ": unsafe pointer signature."); return; }
            if (type.HasElementType && type.GetElementType() is { } element) { Inspect(element, owner, visited); }
            if (type.IsGenericType) { foreach (var argument in type.GetGenericArguments()) { Inspect(argument, owner, visited); } }
            if (type.IsGenericParameter) { foreach (var constraint in type.GetGenericParameterConstraints()) { Inspect(constraint, owner, visited); } }
            var name = (type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName ?? "";
            if (banned.Contains(name) || namespaces.Any(ns => type.Namespace == ns || type.Namespace?.StartsWith(ns + ".", StringComparison.Ordinal) == true))
            { errors.Add(owner + ": prohibited declaration " + name + "."); }
        }
    }

    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
}
