using System.Reflection;
using System.Text.RegularExpressions;
using MediatR;
using Api.SharedKernel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Unit;

public sealed partial class ArchitectureTests
{
    private static readonly Type[] ApiTypes = typeof(Program).Assembly.GetTypes();

    [Fact]
    public void PersistenceTypesLiveInAModulePersistenceFolder()
    {
        var violations = ApiTypes
            .Where(IsPersistenceType)
            .Where(type => type.Namespace is null || !ModulePersistenceNamespace().IsMatch(type.Namespace))
            .Select(type => $"{type.FullName} must live under Modules/<Module>/Infrastructure/Persistence/")
            .ToList();

        violations.Should().BeEmpty();
    }

    [Fact]
    public void ApplicationDeclaresNoStatusEnums()
    {
        var violations = ApplicationTypes()
            .Where(type => type.IsEnum && type.Name.EndsWith("Status", StringComparison.Ordinal))
            .Select(type => $"{type.FullName}: return Result<T> with a SharedKernel Error instead of a status enum (ADR-012)")
            .ToList();

        violations.Should().BeEmpty();
    }

    [Fact]
    public void HandlersReturnResults()
    {
        var publicHandles = ApplicationTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(method => method.Name == "Handle")
            .Select(method => (Handler: method.DeclaringType!, Response: method.ReturnType));
        var mediatRHandlers = ApiTypes
            .SelectMany(type => type.GetInterfaces()
                .Where(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IRequestHandler<,>))
                .Select(contract => (Handler: type, Response: typeof(Task<>).MakeGenericType(contract.GetGenericArguments()[1]))));

        var violations = publicHandles.Concat(mediatRHandlers)
            .Where(handler => !ReturnsResult(handler.Response))
            .Select(handler => $"{handler.Handler.FullName} handles into {handler.Response}; return Task<Result<T>> (ADR-012)")
            .Distinct()
            .ToList();

        violations.Should().BeEmpty();
    }

    [Fact]
    public void UseCasesAreDispatchedThroughMediatR()
    {
        var handlersOutsideMediatR = ApplicationTypes()
            .Where(type => type.IsClass && !type.IsAbstract)
            .Where(type => type.Name.EndsWith("Handler", StringComparison.Ordinal)
                || type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly).Any(method => method.Name == "Handle"))
            .Where(type => !type.GetInterfaces().Any(IsRequestHandler))
            .Select(type => $"{type.FullName} is a handler but does not implement IRequestHandler<,> (ADR-003)");
        var controllersInjectingHandlers = ApiTypes
            .Where(type => type.Namespace?.EndsWith(".Presentation", StringComparison.Ordinal) == true)
            .SelectMany(type => type.GetConstructors().SelectMany(constructor => constructor.GetParameters())
                .Where(parameter => IsRequestHandler(parameter.ParameterType) || parameter.ParameterType.GetInterfaces().Any(IsRequestHandler))
                .Select(parameter => $"{type.FullName} injects {parameter.ParameterType.Name}; inject ISender instead (ADR-003)"));

        handlersOutsideMediatR.Concat(controllersInjectingHandlers).Should().BeEmpty();
    }

    /// <summary>Chat reads Sources and State; neither may know of Chat (`05`, Accepted facts in Chat).</summary>
    [Fact]
    public void SourcesAndStateDoNotReferenceChat()
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        // As below, signatures, fields and hoisted async locals.
        var violations = ApiTypes
            .Where(type => type.Namespace is { } name && (name.StartsWith("Api.Modules.Sources", StringComparison.Ordinal) || name.StartsWith("Api.Modules.State", StringComparison.Ordinal)))
            .SelectMany(type => type.GetFields(members).Select(field => field.FieldType)
                .Concat(type.GetMethods(members).SelectMany(method => method.GetParameters().Select(parameter => parameter.ParameterType).Append(method.ReturnType)))
                .Concat(type.GetConstructors(members).SelectMany(constructor => constructor.GetParameters().Select(parameter => parameter.ParameterType)))
                .Where(reference => reference.ToString().Contains("Api.Modules.Chat", StringComparison.Ordinal))
                .Select(reference => $"{type.FullName} references {reference}; only Chat may depend on the other module"))
            .ToList();

        violations.Should().BeEmpty();
    }

    [Fact]
    public void OnlyInfrastructureTouchesAiProviderSdks()
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        // Signatures, fields and hoisted async locals; a synchronous local inside a method body is not visible here.
        var violations = ApiTypes
            .Where(type => type.Namespace?.Contains(".Infrastructure", StringComparison.Ordinal) != true)
            .SelectMany(type => type.GetFields(members).Select(field => field.FieldType)
                .Concat(type.GetProperties(members).Select(property => property.PropertyType))
                .Concat(type.GetMethods(members).SelectMany(method => method.GetParameters().Select(parameter => parameter.ParameterType).Append(method.ReturnType)))
                .Concat(type.GetConstructors(members).SelectMany(constructor => constructor.GetParameters().Select(parameter => parameter.ParameterType)))
                .Where(ReferencesAiProviderSdk)
                .Select(used => $"{type.FullName} uses {used}; keep provider SDKs behind Common/Ai ports in an Infrastructure namespace (AGENTS, `05`)"))
            .Distinct()
            .ToList();

        violations.Should().BeEmpty();
    }

    private static readonly string[] AiProviderSdkAssemblies = ["OpenAI", "Microsoft.Extensions.AI", "Microsoft.Extensions.AI.Abstractions", "Microsoft.Extensions.AI.OpenAI"];

    private static bool ReferencesAiProviderSdk(Type type) =>
        AiProviderSdkAssemblies.Contains(type.Assembly.GetName().Name)
        || (type.IsGenericType && type.GetGenericArguments().Any(ReferencesAiProviderSdk))
        || (type.HasElementType && ReferencesAiProviderSdk(type.GetElementType()!));

    private static bool IsRequestHandler(Type contract) =>
        contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IRequestHandler<,>);

    [GeneratedRegex(@"\AApi\.Modules\.[^.]+\.Infrastructure\.Persistence(\.|\z)")]
    private static partial Regex ModulePersistenceNamespace();

    private static IEnumerable<Type> ApplicationTypes() =>
        ApiTypes.Where(type => type.Namespace?.Contains(".Application", StringComparison.Ordinal) == true
            && type.Namespace.StartsWith("Api.Modules.", StringComparison.Ordinal));

    private static bool IsPersistenceType(Type type) =>
        typeof(DbContext).IsAssignableFrom(type)
        || typeof(Migration).IsAssignableFrom(type)
        || typeof(ModelSnapshot).IsAssignableFrom(type)
        || type.GetInterfaces().Any(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IEntityTypeConfiguration<>));

    private static bool ReturnsResult(Type returnType) =>
        returnType.IsGenericType
        && returnType.GetGenericTypeDefinition() == typeof(Task<>)
        && returnType.GetGenericArguments()[0] is { IsGenericType: true } inner
        && inner.GetGenericTypeDefinition() == typeof(Result<>);
}
