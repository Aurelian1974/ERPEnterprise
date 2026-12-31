using System.Reflection;
using System.Text.RegularExpressions;
using Erp.Core.Application;
using Erp.Core.Contracts;
using FluentValidation;
using FluentValidation.Internal;
using FluentValidation.Validators;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Architecture.Tests;

/// <summary>
/// O regula de validare fara mesaj propriu are textul comun in romana, cu numele romanesc al campului (R260, NET-11): altfel utilizatorul ar citi textul in engleza
/// al bibliotecii, cu numele din cod. Regulile „Must” nu au un text comun: conditia lor o stie numai cine a scris-o.
/// </summary>
public sealed class ValidationMessageTests
{
    private static readonly Assembly[] Modules =
    [
        typeof(CoreApplicationRegistration).Assembly,
        .. Directory.GetFiles(AppContext.BaseDirectory, "Erp.*.Application.dll").Select(f => Assembly.Load(AssemblyName.GetAssemblyName(f))),
    ];

    [Fact]
    public void Every_rule_without_its_own_message_has_a_romanian_text_with_a_known_field_name()
    {
        new ServiceCollection().AddErpMediator();
        var texts = ValidatorOptions.Global.LanguageManager;
        var general = texts.GetString("NecunoscutValidator");
        var seen = 0;
        var missing = new List<string>();
        foreach (var validator in Modules.Distinct().SelectMany(a => a.GetTypes())
                     .Where(t => t is { IsAbstract: false, ContainsGenericParameters: false } && typeof(IValidator).IsAssignableFrom(t)))
        {
            foreach (var (path, rule, component) in Rules(string.Empty, Create(validator)))
            {
                // Textul comun e cel dat de LanguageManager pentru regula; orice altceva e mesajul scris la regula.
                if (component.GetUnformattedErrorMessage() != texts.GetString(component.Validator.Name))
                {
                    continue;
                }

                seen++;
                if (texts.GetString(component.Validator.Name) is var text && (text == general || text.Length == 0))
                {
                    missing.Add($"{validator.Name}: {path} ({component.Validator.Name}) cere un mesaj propriu.");
                }
                else if (HasCodeName(rule))
                {
                    missing.Add($"{validator.Name}: {path} nu are nume romanesc in FieldLabels.");
                }
            }
        }

        Assert.True(seen > 500, $"Au fost gasite numai {seen} reguli cu textul comun: testul nu mai citeste validatorii.");
        Assert.Empty(missing.Distinct());
    }

    /// <summary>In mesaj ajunge numele din cod: nici regula nu are unul scris (<c>WithName</c>), nici FieldLabels nu il stie.</summary>
    private static bool HasCodeName(IValidationRule rule)
    {
        var formatter = ValidatorOptions.Global.MessageFormatterFactory();
        formatter.AppendPropertyName(rule.GetDisplayName(null));
        formatter.AppendArgument("PropertyPath", rule.PropertyName);
        return string.Equals(formatter.BuildMessage("{PropertyName}").Replace(" ", string.Empty, StringComparison.Ordinal),
            rule.PropertyName.Replace(".", string.Empty, StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Ecranul care trimite numai o parte din randuri inlocuieste pozitia pusa de server cu cea de pe ecran, deci trebuie s-o recunoasca (<c>rowPosition</c>, in
    /// <c>api/problem.ts</c>); altfel ar arata numarul din cerere.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "R260")]
    public void The_screens_recognise_the_row_position_written_by_the_server()
    {
        var source = File.ReadAllText(Path.Combine(TodaySourceTests.RepositoryRoot(), "src", "Web", "erp-web", "src", "api", "problem.ts"));
        var pattern = Regex.Match(source, "const rowPosition = /(.+)/;").Groups[1].Value;
        Assert.NotEmpty(pattern);
        const string Message = "Cantitatea: de completat.";
        foreach (var field in new[] { "lines[0].qty", "rows[11].qty", "order.lines[2].qty", "lines[2].schedules[0].qty", "rows[0].lines[1].qty" })
        {
            var text = new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [Message] }).Errors[field][0];
            Assert.NotEqual(Message, text);
            Assert.Equal(Message, Regex.Replace(text, pattern, string.Empty));
        }
    }

    /// <summary>Validatorii primesc cel mult ceasul sau servicii pe care le folosesc abia la validare.</summary>
    private static IValidator Create(Type type)
    {
        var constructor = type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Single();
        return (IValidator)constructor.Invoke([.. constructor.GetParameters().Select(p => p.ParameterType == typeof(TimeProvider) ? TimeProvider.System : null)]);
    }

    private static IEnumerable<(string Path, IValidationRule Rule, IRuleComponent Component)> Rules(string parent, IValidator validator)
    {
        foreach (var rule in validator.CreateDescriptor().Rules)
        {
            var path = parent + rule.PropertyName;
            foreach (var component in rule.Components)
            {
                if (component.Validator is not IChildValidatorAdaptor)
                {
                    yield return (path, rule, component);
                    continue;
                }

                foreach (var inner in Rules(path + ".", Child(component.Validator)))
                {
                    yield return inner;
                }
            }
        }
    }

    /// <summary>Validatorul unui rand sau al unui obiect din cerere; biblioteca nu il da prin interfata ei publica.</summary>
    private static IValidator Child(IPropertyValidator adaptor)
    {
        for (var type = adaptor.GetType(); type is not null; type = type.BaseType)
        {
            if (type.GetFields(BindingFlags.NonPublic | BindingFlags.Instance).FirstOrDefault(f => typeof(IValidator).IsAssignableFrom(f.FieldType)) is { } field
                && field.GetValue(adaptor) is IValidator validator)
            {
                return validator;
            }
        }

        throw new InvalidOperationException($"Validatorul randului nu se poate citi din {adaptor.GetType()}.");
    }
}
