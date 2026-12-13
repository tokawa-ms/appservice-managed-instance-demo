using System;
using ContosoLegacy.TaxCalculator;
using Xunit;

namespace ContosoInvoice.Tests
{
    public class TaxCalculatorTests
    {
        private readonly TaxCalculator _calculator = new TaxCalculator();

        [Theory]
        [InlineData(1, 10)]
        [InlineData(2, 8)]
        public void GetRatePercent_returns_rate_for_category(int category, int expected)
        {
            Assert.Equal(expected, _calculator.GetRatePercent(category));
        }

        [Fact]
        public void GetRatePercent_rejects_unknown_category()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _calculator.GetRatePercent(3));
        }

        [Theory]
        [InlineData(1009, 1, 100)]   // 100.9 -> 100
        [InlineData(999, 2, 79)]     // 79.92 -> 79
        [InlineData(0, 1, 0)]
        [InlineData(123456789, 2, 9876543)]
        public void CalcTax_rounds_down_once_per_rate(long taxable, int category, long expected)
        {
            Assert.Equal(expected, _calculator.CalcTax(taxable, category));
        }

        [Fact]
        public void CalcTax_rejects_negative_amount()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _calculator.CalcTax(-1, 1));
        }
    }
}
