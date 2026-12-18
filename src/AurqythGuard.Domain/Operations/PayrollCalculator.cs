using System.Text.Json.Serialization;

namespace AurqythGuard.Domain.Operations;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PayrollComponentKind { Earning, Deduction, EmployerContribution }
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PayrollCalculationMethod { Fixed, PercentageOfBasic, PercentageOfGross }

public sealed record PayrollComponentInput(
    string Code,
    string Name,
    PayrollComponentKind Kind,
    PayrollCalculationMethod Method,
    decimal Value,
    bool IsStatutory,
    bool IsTaxable);

public sealed record PayrollComponentLine(
    string Code,
    string Name,
    PayrollComponentKind Kind,
    decimal ConfiguredValue,
    PayrollCalculationMethod Method,
    decimal Amount,
    bool IsStatutory,
    bool IsTaxable);

public sealed record PayrollCalculationResult(
    decimal MonthlyBasic,
    decimal ProratedBasic,
    int PaidDays,
    int PayableDays,
    decimal GrossEarnings,
    decimal EmployeeDeductions,
    decimal EmployerContributions,
    decimal NetPay,
    IReadOnlyList<PayrollComponentLine> Lines);

public static class PayrollCalculator
{
    public static PayrollCalculationResult Calculate(
        decimal monthlyBasic,
        int paidDays,
        int payableDays,
        IReadOnlyCollection<PayrollComponentInput> components)
    {
        ArgumentNullException.ThrowIfNull(components);
        if (monthlyBasic <= 0m) throw new ArgumentOutOfRangeException(nameof(monthlyBasic));
        if (payableDays is < 1 or > 31) throw new ArgumentOutOfRangeException(nameof(payableDays));
        if (paidDays < 0 || paidDays > payableDays) throw new ArgumentOutOfRangeException(nameof(paidDays));

        var normalized = components.Select(component =>
        {
            if (string.IsNullOrWhiteSpace(component.Code) || component.Code.Trim().Length > 40)
                throw new ArgumentException("Component code is required and must not exceed 40 characters.");
            if (string.IsNullOrWhiteSpace(component.Name) || component.Name.Trim().Length > 120)
                throw new ArgumentException("Component name is required and must not exceed 120 characters.");
            if (!Enum.IsDefined(component.Kind) || !Enum.IsDefined(component.Method))
                throw new ArgumentException("Component kind or calculation method is invalid.");
            if (component.Value < 0m || component.Value > 100000000m)
                throw new ArgumentOutOfRangeException(nameof(components), "Component value is outside the supported range.");
            if (component.Method != PayrollCalculationMethod.Fixed && component.Value > 100m)
                throw new ArgumentOutOfRangeException(nameof(components), "Percentage components must be between 0 and 100.");
            if (component.Kind == PayrollComponentKind.Earning && component.Method == PayrollCalculationMethod.PercentageOfGross)
                throw new ArgumentException("Earnings cannot be calculated as a percentage of gross earnings.");
            return component with { Code = component.Code.Trim().ToUpperInvariant(), Name = component.Name.Trim() };
        }).ToArray();

        if (normalized.Select(x => x.Code).Distinct(StringComparer.Ordinal).Count() != normalized.Length)
            throw new ArgumentException("Payroll component codes must be unique.");

        var proratedBasic = Round(monthlyBasic * paidDays / payableDays);
        var lines = new List<PayrollComponentLine>(normalized.Length);
        decimal earnings = proratedBasic;
        decimal deductions = 0m;
        decimal employerContributions = 0m;

        decimal Amount(PayrollComponentInput component, decimal grossBasis)
        {
            var amount = component.Method switch
            {
                PayrollCalculationMethod.Fixed => component.Value * paidDays / payableDays,
                PayrollCalculationMethod.PercentageOfBasic => proratedBasic * component.Value / 100m,
                PayrollCalculationMethod.PercentageOfGross => grossBasis * component.Value / 100m,
                _ => throw new ArgumentOutOfRangeException(nameof(component.Method))
            };
            return Round(amount);
        }

        foreach (var component in normalized.Where(x => x.Kind == PayrollComponentKind.Earning))
        {
            var amount = Amount(component, 0m);
            earnings += amount;
            lines.Add(new(component.Code, component.Name, component.Kind, component.Value, component.Method, amount, component.IsStatutory, component.IsTaxable));
        }

        var gross = Round(earnings);
        foreach (var component in normalized.Where(x => x.Kind == PayrollComponentKind.Deduction))
        {
            var amount = Amount(component, gross);
            deductions += amount;
            lines.Add(new(component.Code, component.Name, component.Kind, component.Value, component.Method, amount, component.IsStatutory, component.IsTaxable));
        }

        foreach (var component in normalized.Where(x => x.Kind == PayrollComponentKind.EmployerContribution))
        {
            var amount = Amount(component, gross);
            employerContributions += amount;
            lines.Add(new(component.Code, component.Name, component.Kind, component.Value, component.Method, amount, component.IsStatutory, component.IsTaxable));
        }

        deductions = Round(deductions);
        employerContributions = Round(employerContributions);
        if (deductions > gross)
            throw new InvalidOperationException("Employee deductions exceed gross earnings; payroll cannot be calculated.");

        return new PayrollCalculationResult(
            Round(monthlyBasic), proratedBasic, paidDays, payableDays, gross, deductions,
            employerContributions, Round(gross - deductions), lines);
    }

    private static decimal Round(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
}
