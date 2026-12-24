using EcoAPI.Filters;
using EcoAPI.Infrastructure;
using EcoAPI.OpenApi;
using EcoBO.Common;
using EcoBO.Models;
using EcoBO.Options;
using EcoRepository.Interfaces;
using EcoRepository.Repositories;
using EcoService.Interfaces;
using EcoService.Services;
using EcoService.Validators;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Scalar.AspNetCore;
using System.Globalization;
using System.Text;

namespace EcoAPI
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // ProblemDetails & Global Exception Handling (RFC 7807)
            builder.Services.AddProblemDetails(options =>
            {
                options.CustomizeProblemDetails = context =>
                {
                    ProblemDetailsHelper.Enrich(context.ProblemDetails, context.HttpContext);
                };
            });
            builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

            // Controllers & FluentValidation
            builder.Services.AddControllers(options =>
                {
                    options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
                    options.Filters.Add<ValidationActionFilter>();
                })
                .ConfigureApiBehaviorOptions(options =>
                {
                    options.InvalidModelStateResponseFactory = context =>
                    {
                        var problemDetails = ProblemDetailsHelper.CreateValidationFromModelState(
                            context.HttpContext,
                            context.ModelState);
                        var result = new ObjectResult(problemDetails)
                        {
                            StatusCode = StatusCodes.Status400BadRequest
                        };
                        result.ContentTypes.Add("application/problem+json");
                        return result;
                    };
                });

            ValidatorOptions.Global.LanguageManager.Culture = CultureInfo.InvariantCulture;
            builder.Services.AddValidatorsFromAssemblyContaining<ContactRequestValidator>();

            builder.Services.AddOpenApi(options => options.AddDocumentTransformer<BearerSecuritySchemeTransformer>());
            builder.Services.AddAuthorization();

            // Fail-Fast Options Binding & Validation
            builder.Services.AddOptions<DatabaseOptions>()
                .BindConfiguration(DatabaseOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            builder.Services.AddOptions<JwtOptions>()
                .BindConfiguration(JwtOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            builder.Services.AddOptions<PayOSOptions>()
                .BindConfiguration(PayOSOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            builder.Services.AddOptions<CloudinaryOptions>()
                .BindConfiguration(CloudinaryOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();

            // DBContext
            builder.Services.AddDbContext<EcoDbContext>(options =>
                options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

            // Caching & Idempotency
            builder.Services.AddMemoryCache();
            builder.Services.AddSingleton<IPaymentIdempotencyStore, MemoryPaymentIdempotencyStore>();

            // Service DI
            builder.Services.AddScoped<IPayOSService, PayOSService>();
            builder.Services.AddScoped<IFeedbackService, FeedbackService>();
            builder.Services.AddScoped<IContactService, ContactService>();
            builder.Services.AddScoped<IDashboardService, DashboardService>();
            builder.Services.AddScoped<ICommunityService, CommunityService>();
            builder.Services.AddScoped<IMediaService, MediaService>();
            builder.Services.AddScoped<IEventService, EventService>();

            // Repository DI
            builder.Services.AddScoped<IWebLogRepository, WebLogRepository>();
            builder.Services.AddScoped<IFeedbackRepository, FeedbackRepository>();
            builder.Services.AddScoped<IContactRepository, ContactRepository>();
            builder.Services.AddScoped<ITransactionHistoryRepository, TransactionHistoryRepository>();
            builder.Services.AddScoped<ICommunityRepository, CommunityRepository>();
            builder.Services.AddScoped<IUserRepository, UserRepository>();
            builder.Services.AddScoped<IEventRepository, EventRepository>();

            // CORS Configuration
            var allowedOrigins = builder.Configuration.GetSection("AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();

            builder.Services.AddCors(options =>
            {
                options.AddPolicy("AllowTrustedOrigins", policy =>
                {
                    policy.WithOrigins(allowedOrigins)
                        .AllowAnyHeader()
                        .AllowAnyMethod()
                        .AllowCredentials();
                });
            });

            // JWT Authentication configured lazily from validated IOptions<JwtOptions>
            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer();

            builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
                .Configure<IOptions<JwtOptions>>((jwtBearerOptions, jwtOptionsAccessor) =>
                {
                    var jwt = jwtOptionsAccessor.Value;
                    jwtBearerOptions.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
                        ValidateIssuer = true,
                        ValidIssuer = jwt.Issuer,
                        ValidateAudience = true,
                        ValidAudience = jwt.Audience,
                        ValidateLifetime = true,
                        ClockSkew = TimeSpan.Zero
                    };

                    jwtBearerOptions.Events = new JwtBearerEvents
                    {
                        OnChallenge = async context =>
                        {
                            context.HandleResponse();
                            var problemDetails = ProblemDetailsHelper.Create(
                                context.HttpContext,
                                StatusCodes.Status401Unauthorized,
                                ErrorCodes.AUTH_UNAUTHORIZED,
                                "Unauthorized",
                                "Authentication is required or the access token is invalid.");

                            await ProblemDetailsHelper.WriteAsync(context.HttpContext, problemDetails);
                        },
                        OnForbidden = async context =>
                        {
                            var problemDetails = ProblemDetailsHelper.Create(
                                context.HttpContext,
                                StatusCodes.Status403Forbidden,
                                ErrorCodes.AUTH_FORBIDDEN,
                                "Forbidden",
                                "You do not have permission to access this resource.");

                            await ProblemDetailsHelper.WriteAsync(context.HttpContext, problemDetails);
                        }
                    };
                });

            // Health Checks
            builder.Services.AddHealthChecks()
                .AddDbContextCheck<EcoDbContext>();

            var app = builder.Build();

            app.UseForwardedHeaders(new ForwardedHeadersOptions
            {
                ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor |
                                   Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto
            });

            app.UseExceptionHandler();
            app.UseStatusCodePages();

            if (app.Environment.IsDevelopment())
            {
                app.MapOpenApi();
                app.MapScalarApiReference(options =>
                {
                    options.WithTitle("EcoAPI v1");
                    options.AddPreferredSecuritySchemes("Bearer");
                });
            }

            app.UseHttpsRedirection();

            app.MapHealthChecks("/health");

            app.UseCors("AllowTrustedOrigins");

            app.UseAuthentication();
            app.UseAuthorization();

            app.MapControllers();

            app.Run();
        }
    }
}
