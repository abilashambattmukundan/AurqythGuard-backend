using AurqythGuard.Domain.Operations;

namespace AurqythGuard.UnitTests;

public sealed class PayrollCalculatorTests
{
    [Fact]
    public void Calculate_UsesTenantConfiguredStatutoryComponentsAndKeepsEmployerCostSeparate()
    {
        var result = PayrollCalculator.Calculate(30000m, 26, 26,
        [
            new("HRA", "House rent allowance", PayrollComponentKind.Earning, PayrollCalculationMethod.PercentageOfBasic, 40m, false, true),
            new("TRAVEL", "Travel allowance", PayrollComponentKind.Earning, PayrollCalculationMethod.Fixed, 2600m, false, true),
            new("PF", "Employee provident fund", PayrollComponentKind.Deduction, PayrollCalculationMethod.PercentageOfBasic, 12m, true, false),
            new("ESI", "Employee insurance", PayrollComponentKind.Deduction, PayrollCalculationMethod.PercentageOfGross, 0.75m, true, false),
            new("ER-PF", "Employer provident fund", PayrollComponentKind.EmployerContribution, PayrollCalculationMethod.PercentageOfBasic, 13m, true, false)
        ]);

        Assert.Equal(44600m, result.GrossEarnings);
        Assert.Equal(3600m, result.Lines.Single(x => x.Code == "PF").Amount);
        Assert.Equal(334.50m, result.Lines.Single(x => x.Code == "ESI").Amount);
        Assert.Equal(3934.50m, result.EmployeeDeductions);
        Assert.Equal(3900m, result.EmployerContributions);
        Assert.Equal(40665.50m, result.NetPay);
        Assert.DoesNotContain(result.Lines, x => x.Kind == PayrollComponentKind.EmployerContribution && x.Amount > result.EmployerContributions);
    }

    [Fact]
    public void Calculate_PrOratesBasicAndFixedComponentsForUnpaidDays()
    {
        var result = PayrollCalculator.Calculate(30000m, 13, 26,
        [
            new("MEAL", "Meal allowance", PayrollComponentKind.Earning, PayrollCalculationMethod.Fixed, 2600m, false, false)
        ]);

        Assert.Equal(15000m, result.ProratedBasic);
        Assert.Equal(1300m, result.Lines.Single().Amount);
        Assert.Equal(16300m, result.GrossEarnings);
        Assert.Equal(16300m, result.NetPay);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    public void Calculate_RejectsPayableDaysOutsideSupportedMonthRange(int payableDays)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PayrollCalculator.Calculate(30000m, 1, payableDays, []));
    }

    [Fact]
    public void Calculate_RejectsDuplicateComponentCodes()
    {
        var components = new[]
        {
            new PayrollComponentInput("PF", "Provident fund", PayrollComponentKind.Deduction, PayrollCalculationMethod.Fixed, 100m, true, false),
            new PayrollComponentInput(" pf ", "Duplicate", PayrollComponentKind.Deduction, PayrollCalculationMethod.Fixed, 100m, true, false)
        };
        Assert.Throws<ArgumentException>(() => PayrollCalculator.Calculate(10000m, 26, 26, components));
    }

    [Fact]
    public void Calculate_RejectsPercentageEarningsBasedOnGrossToAvoidCircularCalculation()
    {
        var components = new[]
        {
            new PayrollComponentInput("BONUS", "Bonus", PayrollComponentKind.Earning, PayrollCalculationMethod.PercentageOfGross, 10m, false, true)
        };
        Assert.Throws<ArgumentException>(() => PayrollCalculator.Calculate(10000m, 26, 26, components));
    }

    [Fact]
    public void Calculate_RejectsDeductionsGreaterThanGross()
    {
        var components = new[]
        {
            new PayrollComponentInput("RECOVERY", "Recovery", PayrollComponentKind.Deduction, PayrollCalculationMethod.Fixed, 20000m, false, false)
        };
        Assert.Throws<InvalidOperationException>(() => PayrollCalculator.Calculate(10000m, 26, 26, components));
    }

    [Fact]
    public void Calculate_RoundsMidpointsAwayFromZero()
    {
        var result = PayrollCalculator.Calculate(100.01m, 1, 1,
        [
            new("HALF", "Half rupee test", PayrollComponentKind.Earning, PayrollCalculationMethod.Fixed, 0.005m, false, false)
        ]);
        Assert.Equal(0.01m, result.Lines.Single().Amount);
    }
    [Fact]
    public void PayrollRecord_PublishesDraftExactlyOnce()
    {
        var record = new PayrollRecord(
            Guid.NewGuid(), Guid.NewGuid(), 2026, 12, 30000m, 2500m,
            "INR", "PAY-2026-12", "{}");

        record.Publish();

        Assert.Equal("Published", record.State);
        Assert.NotNull(record.PublishedAt);
        Assert.Throws<InvalidOperationException>(() => record.Publish());
    }
}
