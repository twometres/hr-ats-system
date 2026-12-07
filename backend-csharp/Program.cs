using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddHttpClient();

var connString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Host=postgres;Port=5432;Database=hr_ats;Username=postgres;Password=postgres";

builder.Services.AddDbContext<AtsDbContext>(opt => opt.UseNpgsql(connString));

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI();

// 1. Получить все резюме (с фильтрацией по статусу или отделу)
app.MapGet("/api/resumes", async (string? status, string? department, AtsDbContext db) =>
{
    var query = db.Resumes.AsQueryable();
    if (!string.IsNullOrEmpty(status)) query = query.Where(r => r.Status == status);
    if (!string.IsNullOrEmpty(department)) query = query.Where(r => r.Department == department);
    return await query.OrderByDescending(r => r.Id).ToListAsync();
});

// 2. Загрузить новое резюме + автоматическая ML-классификация
app.MapPost("/api/resumes", async (CreateResumeDto dto, AtsDbContext db, IHttpClientFactory httpFactory) =>
{
    var resume = new Resume
    {
        CandidateName = dto.CandidateName,
        ContactEmail = dto.ContactEmail,
        ResumeText = dto.ResumeText,
        Status = "NEW"
    };

    try
    {
        var client = httpFactory.CreateClient();
        var mlUrl = Environment.GetEnvironmentVariable("ML_SERVICE_URL") ?? "http://ml-service:8000/classify";
        var response = await client.PostAsJsonAsync(mlUrl, new { text = dto.ResumeText });

        if (response.IsSuccessStatusCode)
        {
            var pred = await response.Content.ReadFromJsonAsync<MlPredictionDto>();
            if (pred != null)
            {
                resume.Department = pred.department;
                resume.Grade = pred.grade;
                resume.EmploymentType = pred.employment_type;
            }
        }
    }
    catch
    {
        // Отказоустойчивость: если ML-сервис недоступен, резюме сохраняется для ручного разбора
        resume.Department = "Unclassified";
        resume.Grade = "Unknown";
        resume.EmploymentType = "Unknown";
    }

    db.Resumes.Add(resume);
    await db.SaveChangesAsync();
    return Results.Created($"/api/resumes/{resume.Id}", resume);
});

// 3. Назначить рекрутера и изменить статус кандидата
app.MapPatch("/api/resumes/{id}/workflow", async (int id, UpdateWorkflowDto dto, AtsDbContext db) =>
{
    var resume = await db.Resumes.FindAsync(id);
    if (resume == null) return Results.NotFound();

    if (!string.IsNullOrEmpty(dto.Status)) resume.Status = dto.Status;
    if (!string.IsNullOrEmpty(dto.AssignedRecruiter)) resume.AssignedRecruiter = dto.AssignedRecruiter;

    await db.SaveChangesAsync();
    return Results.Ok(resume);
});

app.Run();

// Модели и DbContext
public record CreateResumeDto(string CandidateName, string ContactEmail, string ResumeText);
public record UpdateWorkflowDto(string? Status, string? AssignedRecruiter);
public record MlPredictionDto(string department, string grade, string employment_type);

[Table("resumes")]
public class Resume
{
    [Column("id")] public int Id { get; set; }
    [Column("candidate_name")] public string CandidateName { get; set; } = string.Empty;
    [Column("contact_email")] public string ContactEmail { get; set; } = string.Empty;
    [Column("resume_text")] public string ResumeText { get; set; } = string.Empty;
    [Column("status")] public string Status { get; set; } = "NEW";
    [Column("assigned_recruiter")] public string? AssignedRecruiter { get; set; }
    [Column("department")] public string? Department { get; set; }
    [Column("grade")] public string? Grade { get; set; }
    [Column("employment_type")] public string? EmploymentType { get; set; }
    [Column("created_at")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class AtsDbContext : DbContext
{
    public AtsDbContext(DbContextOptions<AtsDbContext> options) : base(options) { }
    public DbSet<Resume> Resumes => Set<Resume>();
}