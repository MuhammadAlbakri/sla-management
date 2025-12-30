using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using SLAMgmt.API.Infrastructure;                // SbuSelectionMiddleware
using SLAMgmt.API.Infrastructure.Security;      // ICurrentContext, CurrentContext
using SLAMgmt.Infrastructure;                   // AppDbContext, AppDbSeeder, services
using SLAMgmt.Infrastructure.Data;              // ExcelImporter
using SLAMgmt.Infrastructure.Services;
using System.IdentityModel.Tokens.Jwt;          // <-- ADDED
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

var b = WebApplication.CreateBuilder(args);

// ---------- Kestrel / Hosting limits (large uploads, PDFs) ----------
b.WebHost.ConfigureKestrel(o =>
{
    o.Limits.MaxRequestBodySize = 200 * 1024 * 1024; // 200 MB
});

// ---------- DB ----------
b.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlServer(b.Configuration.GetConnectionString("Default")));

// ---------- Controllers + JSON ----------
b.Services
    .AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        o.JsonSerializerOptions.Converters.Add(new DateOnlyJsonConverter());
        o.JsonSerializerOptions.Converters.Add(new NullableDateOnlyJsonConverter());
        o.JsonSerializerOptions.Converters.Add(new TimeOnlyJsonConverter());
    });

b.Services.Configure<JsonOptions>(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.Converters.Add(new DateOnlyJsonConverter());
    o.SerializerOptions.Converters.Add(new NullableDateOnlyJsonConverter());
    o.SerializerOptions.Converters.Add(new TimeOnlyJsonConverter());
});

// ---------- Swagger with JWT ----------
b.Services.AddEndpointsApiExplorer();
b.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "SLAMgmt.API", Version = "v1" });
    c.MapType<DateOnly>(() => new OpenApiSchema { Type = "string", Format = "date" });
    c.MapType<DateOnly?>(() => new OpenApiSchema { Type = "string", Format = "date", Nullable = true });

    var jwtScheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Description = "Enter: Bearer {token}",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
    };

    c.AddSecurityDefinition("Bearer", jwtScheme);
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        { jwtScheme, Array.Empty<string>() }
    });
});

// ---------- Validators ----------
b.Services.AddValidatorsFromAssemblyContaining<Program>();

// ---------- Auth (JWT) ----------
// keep claim types predictable
JwtSecurityTokenHandler.DefaultMapInboundClaims = false;

var key = Encoding.UTF8.GetBytes(b.Configuration["Jwt:Key"]!);
b.Services.AddAuthentication(o =>
{
    o.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    o.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(o =>
{
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = b.Configuration["Jwt:Issuer"],
        ValidAudience = b.Configuration["Jwt:Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(key),
        ClockSkew = TimeSpan.FromMinutes(2),

        // ✅ matches AuthController.BuildJwt()
        RoleClaimType = ClaimTypes.Role,
        NameClaimType = ClaimTypes.Upn
    };
});

// ---------- Authorization (policies) ----------
b.Services.AddAuthorization(options =>
{
    options.AddPolicy("PlatformAdmin", p => p.RequireRole("Platform Admin"));

    options.AddPolicy("Viewer", p =>
        p.RequireRole("Platform Admin", "IT Executive", "ITAccountManager"));

    options.AddPolicy("SbuDataManager", p => p.RequireAssertion(context =>
    {
        var http = context.Resource as HttpContext;
        var cc = http?.RequestServices.GetService<ICurrentContext>();
        return (cc?.IsPlatformAdmin ?? false) || (cc?.IsSbuAccountManager ?? false);
    }));

    options.AddPolicy("DemandActions", p => p.RequireAssertion(context =>
    {
        var http = context.Resource as HttpContext;
        var cc = http?.RequestServices.GetService<ICurrentContext>();
        return (cc?.IsPlatformAdmin ?? false)
            || (cc?.IsSbuDemandManager ?? false)
            || (cc?.IsSbuAccountManager ?? false);
    }));
});

// ---------- CORS ----------
b.Services.AddCors(p => p.AddDefaultPolicy(c => c
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowAnyOrigin()
));

// ---------- DI ----------
b.Services.AddScoped<IAuthService, AuthService>();
b.Services.AddScoped<IEmailService, EmailService>();
b.Services.AddScoped<IFileStorage, FileStorage>();
b.Services.AddScoped<IPdfService, PdfService>();
b.Services.AddScoped<IActivityLogger, ActivityLogger>();
b.Services.AddScoped<IExcelExportService, ExcelExportService>();


b.Services.AddHttpContextAccessor();
b.Services.AddScoped<ICurrentContext, CurrentContext>();

b.Services.AddRouting(o => o.LowercaseUrls = true);

var app = b.Build();

// ---------- Pipeline ----------
app.UseSwagger();
app.UseSwaggerUI();

app.UseHttpsRedirection();
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseCors();

app.UseAuthentication();
app.UseMiddleware<SbuSelectionMiddleware>(); // sets SBU claim
app.UseAuthorization();

app.MapControllers();

// ===== DB seed on startup =====
try
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await DbSeeder.SeedAsync(db);

    if (app.Environment.IsDevelopment())
    {
        using var importScope = app.Services.CreateScope();
        var importDb = importScope.ServiceProvider.GetRequiredService<AppDbContext>();

        var excelPath = Path.Combine(app.Environment.ContentRootPath, "Data", "IT Services - Ownership.xlsx");
        app.Logger.LogInformation("Excel import path: {Path}", excelPath);

        if (System.IO.File.Exists(excelPath))
        {
            try
            {
                var importer = new ExcelImporter(importDb);
                var (inserted, updated, headerRow, hdrs) = importer.ImportServicesFromExcel(excelPath);
                app.Logger.LogInformation(
                    "Excel import finished. HeaderRow={HeaderRow} Inserted={Inserted} Updated={Updated} Headers={Headers}",
                    headerRow, inserted, updated, string.Join(" | ", hdrs)
                );
            }
            catch (Exception ex)
            {
                app.Logger.LogError(ex, "Excel import failed");
            }
        }
        else
        {
            app.Logger.LogWarning("Excel import skipped: file not found at {Path}", excelPath);
        }
    }
}
catch (Exception ex)
{
    app.Logger.LogError(ex, "DB seeding or import failed");
}

app.Run();

#region JSON Converters

file sealed class DateOnlyJsonConverter : JsonConverter<DateOnly>
{
    private const string Format = "yyyy-MM-dd";
    public override DateOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => DateOnly.Parse(reader.GetString()!);
    public override void Write(Utf8JsonWriter writer, DateOnly value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString(Format));
}

file sealed class NullableDateOnlyJsonConverter : JsonConverter<DateOnly?>
{
    private const string Format = "yyyy-MM-dd";
    public override DateOnly? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        var s = reader.GetString();
        if (string.IsNullOrWhiteSpace(s)) return null;
        return DateOnly.Parse(s);
    }
    public override void Write(Utf8JsonWriter writer, DateOnly? value, JsonSerializerOptions options)
    {
        if (value.HasValue) writer.WriteStringValue(value.Value.ToString(Format));
        else writer.WriteNullValue();
    }
}

file sealed class TimeOnlyJsonConverter : JsonConverter<TimeOnly>
{
    private const string Format = @"HH\:mm\:ss";
    public override TimeOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => TimeOnly.Parse(reader.GetString()!);
    public override void Write(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToString(Format));
}

#endregion
