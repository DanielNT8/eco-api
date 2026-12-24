using EcoAPI.Tests.Fixtures;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;

namespace EcoAPI.Tests;

public sealed class OptionsValidationTests
{
    public static TheoryData<string, string?> InvalidOptionCases => new()
    {
        { "JwtOptions:Key", null },
        { "JwtOptions:Key", "" },
        { "JwtOptions:Key", "too-short-jwt-signing-key" },
        { "PayOSOptions:ChecksumKey", "" },
        { "PayOSOptions:ReturnUrl", null },
        { "PayOSOptions:ReturnUrl", "" },
        { "PayOSOptions:ReturnUrl", "not-a-url" },
        { "PayOSOptions:CancelUrl", null },
        { "PayOSOptions:CancelUrl", "" },
        { "PayOSOptions:CancelUrl", "not-a-url" },
        { "CloudinaryOptions:ApiSecret", "" },
        { "ConnectionStrings:DefaultConnection", "" }
    };

    [Theory]
    [MemberData(nameof(InvalidOptionCases))]
    public void HostStartup_InProduction_WithInvalidOptions_ThrowsOptionsValidationException(
        string configKey,
        string? invalidValue)
    {
        using var factory = new ProductionOptionsFactory(new Dictionary<string, string?>
        {
            [configKey] = invalidValue
        });

        var exception = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.NotEmpty(exception.Failures);
    }

    [Fact]
    public void HostStartup_InProduction_WithValidDummyOptions_Succeeds()
    {
        using var factory = new ProductionOptionsFactory();
        using var client = factory.CreateClient();

        Assert.NotNull(client);
    }

    private sealed class ProductionOptionsFactory : WebApplicationFactory<Program>
    {
        private readonly IReadOnlyDictionary<string, string?>? _overrides;

        public ProductionOptionsFactory(IReadOnlyDictionary<string, string?>? overrides = null)
        {
            _overrides = overrides;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");

            builder.ConfigureAppConfiguration((_, configBuilder) =>
            {
                EcoApiWebApplicationFactory.StripSecretsAndInjectTestConfig(configBuilder, _overrides);
            });
        }
    }
}
