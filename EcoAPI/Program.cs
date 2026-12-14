using EcoAPI.OpenApi;
using EcoBO.DTO.PayOS;
using EcoBO.Models;
using EcoBO.Settings;
using EcoRepository.Interfaces;
using EcoRepository.Repositories;
using EcoService;
using EcoService.Interfaces;
using EcoService.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Scalar.AspNetCore;
using System.Text;


namespace EcoAPI
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Add services to the container.

            builder.Services.AddControllers();
            builder.Services.AddOpenApi(options => options.AddDocumentTransformer<BearerSecuritySchemeTransformer>());




            builder.Services.AddAuthorization();

            // DBContext
            builder.Services.AddDbContext<EcoDbContext>(options =>
                options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));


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

            // 🔒 CORS CONFIGURATION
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

            // Lấy cấu hình (Shared Config)
            var jwtSettings = builder.Configuration.GetSection("JwtSettings").Get<JwtSettings>();
            builder.Services.Configure<CloudinarySettings>(builder.Configuration.GetSection("CloudinarySettings"));
            builder.Services.Configure<PayOSSettings>(builder.Configuration.GetSection("PayOS"));

            // Chỉ cấu hình xác thực (Verify), KHÔNG cấu hình sinh token
            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        // Kiểm tra chữ ký: Quan trọng nhất. Nếu Key không khớp -> Token giả -> Chặn
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.Key)),

                        // Kiểm tra xem Token này có phải do "EcoIdentityServer" cấp không?
                        ValidateIssuer = true,
                        ValidIssuer = jwtSettings.Issuer,

                        // Kiểm tra xem Token này có phải dành cho hệ thống này không?
                        ValidateAudience = true,
                        ValidAudience = jwtSettings.Audience,

                        // Kiểm tra hạn sử dụng
                        ValidateLifetime = true,
                        ClockSkew = TimeSpan.Zero
                    };
                });


            // Health Checks: Giúp Load Balancer biết service còn sống không
            builder.Services.AddHealthChecks()
                .AddDbContextCheck<EcoDbContext>(); // Check xem DB có connect được không



            var app = builder.Build();

            // Listen on Render's provided port
            //var port = Environment.GetEnvironmentVariable("PORT") ?? "8080";
            //app.Urls.Add($"http://*:{port}");

            // Cấu hình để nhận diện đúng IP và Protocol (HTTPS) từ Render Load Balancer
            app.UseForwardedHeaders(new ForwardedHeadersOptions
            {
                ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor |
                                   Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto
            });

            // Configure the HTTP request pipeline.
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
