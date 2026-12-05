using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Oficina.Infraestrutura;

/// <summary>
/// Usado só pelo <c>dotnet ef</c> para gerar migrations sem subir a API.
/// A conexão não é aberta; ela só define o provedor PostgreSQL.
/// </summary>
public sealed class OficinaDbFactory : IDesignTimeDbContextFactory<OficinaDb>
{
    public OficinaDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<OficinaDb>()
        .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__Oficina")
            ?? "Host=localhost;Database=oficina;Username=oficina")
        .Options);
}
