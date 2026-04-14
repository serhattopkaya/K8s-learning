using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Configure database connection
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Host=localhost;Database=itemsdb;Username=postgres;Password=postgres";

builder.Services.AddDbContext<ItemsDb>(options =>
    options.UseNpgsql(connectionString));

// Add CORS for Angular frontend
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

var app = builder.Build();

// Apply migrations on startup
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ItemsDb>();
    db.Database.EnsureCreated();
}

app.UseCors();

// Health check endpoint
app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

// GET /items - List all items
app.MapGet("/items", async (ItemsDb db) =>
    await db.Items.ToListAsync());

// GET /items/{id} - Get single item
app.MapGet("/items/{id:int}", async (int id, ItemsDb db) =>
    await db.Items.FindAsync(id) is Item item
        ? Results.Ok(item)
        : Results.NotFound());

// POST /items - Create new item
app.MapPost("/items", async (CreateItemRequest request, ItemsDb db) =>
{
    var item = new Item
    {
        Name = request.Name,
        Description = request.Description,
        CreatedAt = DateTime.UtcNow
    };

    db.Items.Add(item);
    await db.SaveChangesAsync();

    return Results.Created($"/items/{item.Id}", item);
});

app.Run();

// === Models ===

public class Item
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class CreateItemRequest
{
    public required string Name { get; set; }
    public string? Description { get; set; }
}

// === Database Context ===

public class ItemsDb : DbContext
{
    public ItemsDb(DbContextOptions<ItemsDb> options) : base(options) { }
    public DbSet<Item> Items => Set<Item>();
}
