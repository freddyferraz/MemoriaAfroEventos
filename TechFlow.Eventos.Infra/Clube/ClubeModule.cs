using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TechFlow.Eventos.Core.Clube;
using TechFlow.Eventos.Core.Ingressos;
using TechFlow.Eventos.Core.Pagamentos;
using TechFlow.Eventos.Infra.Data;

namespace TechFlow.Eventos.Infra.Clube;

public class ClubeRepository : IClubeRepository
{
    private readonly AppDbContext _db;

    public ClubeRepository(AppDbContext db) => _db = db;

    public async Task AdicionarAssinaturaAsync(AssinaturaClube assinatura) => await _db.AssinaturasClube.AddAsync(assinatura);

    public Task<AssinaturaClube?> ObterAssinaturaAsync(int id) => _db.AssinaturasClube.FirstOrDefaultAsync(a => a.Id == id);

    public async Task<IReadOnlyList<AssinaturaClube>> ListarAssinaturasAtivasAsync(string usuarioId, DateTime agoraUtc) =>
        await _db.AssinaturasClube.Where(a => a.UsuarioId == usuarioId && a.Status == StatusAssinaturaClube.Ativa && a.ValidaAte > agoraUtc).ToListAsync();

    public async Task<IReadOnlyList<AssinaturaClube>> ListarTodasAtivasAsync(DateTime agoraUtc) =>
        await _db.AssinaturasClube.Where(a => a.Status == StatusAssinaturaClube.Ativa && a.ValidaAte > agoraUtc).ToListAsync();

    public async Task AdicionarMovimentoAsync(MovimentoPontos movimento) => await _db.MovimentosPontos.AddAsync(movimento);

    // Considera também o que ainda não foi gravado: o crédito mensal e os handlers adicionam e consultam na mesma execução.
    public async Task<bool> ExisteChaveAsync(string usuarioId, string chave) =>
        _db.MovimentosPontos.Local.Any(m => m.UsuarioId == usuarioId && m.Chave == chave)
        || await _db.MovimentosPontos.AnyAsync(m => m.UsuarioId == usuarioId && m.Chave == chave);

    public async Task<int> SaldoAsync(string usuarioId)
    {
        var gravado = await _db.MovimentosPontos.Where(m => m.UsuarioId == usuarioId).SumAsync(m => (int?)m.Pontos) ?? 0;
        var pendente = _db.MovimentosPontos.Local.Where(m => m.UsuarioId == usuarioId && _db.Entry(m).State == EntityState.Added).Sum(m => m.Pontos);
        return gravado + pendente;
    }

    public async Task<IReadOnlyList<MovimentoPontos>> ListarMovimentosAsync(string usuarioId, int limite) =>
        await _db.MovimentosPontos.AsNoTracking().Where(m => m.UsuarioId == usuarioId).OrderByDescending(m => m.CriadoEm).ThenByDescending(m => m.Id).Take(limite).ToListAsync();

    public async Task AdicionarResgateAsync(Resgate resgate) => await _db.Resgates.AddAsync(resgate);

    public Task<Resgate?> ObterResgatePorCodigoAsync(string usuarioId, string codigo) =>
        _db.Resgates.FirstOrDefaultAsync(r => r.UsuarioId == usuarioId && r.Codigo == codigo.ToUpper());

    public Task<Resgate?> ObterResgateDaCompraAsync(int compraId) => _db.Resgates.FirstOrDefaultAsync(r => r.CompraIngressoId == compraId);

    public async Task<IReadOnlyList<Resgate>> ListarResgatesAsync(string usuarioId) =>
        await _db.Resgates.AsNoTracking().Where(r => r.UsuarioId == usuarioId).OrderByDescending(r => r.CriadoEm).ToListAsync();

    public async Task AdicionarUsoAsync(UsoBeneficio uso) => await _db.UsosBeneficio.AddAsync(uso);

    public async Task<IReadOnlyList<UsoBeneficio>> ListarUsosAsync(string usuarioId) =>
        await _db.UsosBeneficio.Where(u => u.UsuarioId == usuarioId).ToListAsync();

    public Task<UsoBeneficio?> ObterUsoDaCompraAsync(int compraId) => _db.UsosBeneficio.FirstOrDefaultAsync(u => u.CompraIngressoId == compraId);

    public Task SalvarAlteracoesAsync() => _db.SaveChangesAsync();
}

public static class ClubeModelConfig
{
    public static void Aplicar(ModelBuilder b)
    {
        b.Entity<AssinaturaClube>(a =>
        {
            a.Property(x => x.UsuarioId).IsRequired();
            a.HasIndex(x => new { x.UsuarioId, x.Status });
            a.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<MovimentoPontos>(m =>
        {
            m.Property(x => x.UsuarioId).IsRequired();
            m.Property(x => x.Descricao).HasMaxLength(300);
            m.Property(x => x.Chave).HasMaxLength(120);
            m.HasIndex(x => new { x.UsuarioId, x.Chave }).IsUnique(); // chave nula pode repetir; chave preenchida é única por usuário
            m.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Resgate>(r =>
        {
            r.Property(x => x.UsuarioId).IsRequired();
            r.Property(x => x.Titulo).HasMaxLength(200);
            r.Property(x => x.Codigo).HasMaxLength(20).IsRequired();
            r.Property(x => x.Valor).HasPrecision(12, 2);
            r.HasIndex(x => new { x.UsuarioId, x.Codigo }).IsUnique();
            r.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<UsoBeneficio>(u =>
        {
            u.Property(x => x.UsuarioId).IsRequired();
            u.HasIndex(x => new { x.UsuarioId, x.Tipo });
            u.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>Pontuação mensal automática: ao iniciar e a cada 6 horas, credita os pontos dos meses que faltam de cada assinante ativo.</summary>
public class PontuacaoMensalWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PontuacaoMensalWorker> _log;

    public PontuacaoMensalWorker(IServiceScopeFactory scopes, ILogger<PontuacaoMensalWorker> log)
    {
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var relogio = new PeriodicTimer(TimeSpan.FromHours(6));
        try
        {
            do
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    var clube = scope.ServiceProvider.GetRequiredService<ClubeService>();
                    var creditos = await clube.CreditarPontosMensaisAsync(DateTime.UtcNow);
                    if (creditos > 0) _log.LogInformation("Clube: {Qtd} crédito(s) mensal(is) de pontos lançado(s).", creditos);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.LogWarning(ex, "Falha na pontuação mensal do Clube.");
                }
            }
            while (await relogio.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // desligamento da aplicação
        }
    }
}

public static class ClubeModule
{
    /// <summary>Registra o módulo Clube: assinatura mensal e anual, descontos em ingressos, pontos de fidelidade e resgates.</summary>
    public static IServiceCollection AddClubeModule(this IServiceCollection services)
    {
        services.AddScoped<IClubeRepository, ClubeRepository>();
        services.AddScoped<ClubeService>();
        services.AddScoped<IDescontoIngresso, DescontoIngressoClube>();

        services.AddScoped<IPagamentoConfirmadoHandler, ClubePagamentoHandler>();
        services.AddScoped<IPagamentoConfirmadoHandler>(sp => new PontosPorCompraHandler(sp.GetRequiredService<IClubeRepository>(), TipoPagamento.Pedido));
        services.AddScoped<IPagamentoConfirmadoHandler>(sp => new PontosPorCompraHandler(sp.GetRequiredService<IClubeRepository>(), TipoPagamento.Ingresso));

        services.AddHostedService<PontuacaoMensalWorker>();
        return services;
    }
}
