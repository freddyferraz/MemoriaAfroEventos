namespace TechFlow.Eventos.Core.Clube;

public enum PlanoClube
{
    Mensal = 1,
    Anual = 2
}

public enum StatusAssinaturaClube
{
    AguardandoPagamento = 1,
    Ativa = 2
}

public enum TipoBeneficio
{
    Desconto10 = 1,
    Desconto50 = 2
}

public enum TipoMovimento
{
    Mensal = 1,
    Compra = 2,
    Resgate = 3,
    Ajuste = 4
}

public enum TipoRecompensa
{
    Desconto = 1,
    IngressoCortesia = 2,
    Ativacao = 3
}

public enum StatusResgate
{
    Disponivel = 1,
    Usado = 2
}

/// <summary>Plano do Clube. Para mudar preços, pontos ou benefícios, edite <see cref="CatalogoClube"/>.</summary>
public record InfoPlanoClube(PlanoClube Id, string Nome, decimal Preco, int Dias, decimal PrecoPorMes, int PontosPorMes, double PontosPorReal,
    bool TemDesconto50, string[] Beneficios);

public record Recompensa(int Id, TipoRecompensa Tipo, string Titulo, string Descricao, int Pontos, decimal Valor);

public static class CatalogoClube
{
    public const int PercentualDesconto10 = 10;
    public const int PercentualDesconto50 = 50;

    /// <summary>O desconto de 50% do plano anual volta a cada 5 meses.</summary>
    public const int MesesEntreDesconto50 = 5;

    public const int ValidadeResgateDias = 90;

    public static readonly IReadOnlyList<InfoPlanoClube> Planos = new[]
    {
        new InfoPlanoClube(PlanoClube.Mensal, "Clube Mensal", 20m, 30, 20m, 100, 1.0, false, new[]
        {
            "10% de desconto em ingressos de um evento por mês",
            "100 pontos de fidelidade por mês",
            "1 ponto a cada R$ 1 em compras de ingressos e produtos"
        }),
        new InfoPlanoClube(PlanoClube.Anual, "Clube Anual", 180m, 365, 15m, 150, 1.5, true, new[]
        {
            "10% de desconto em ingressos de um evento por mês",
            "50% de desconto em ingressos de um evento a cada 5 meses",
            "150 pontos de fidelidade por mês",
            "1,5 ponto a cada R$ 1 em compras de ingressos e produtos"
        })
    };

    public static InfoPlanoClube? Obter(PlanoClube id) => Planos.FirstOrDefault(p => p.Id == id);

    public static readonly IReadOnlyList<Recompensa> Recompensas = new[]
    {
        new Recompensa(1, TipoRecompensa.Desconto, "R$ 10 de desconto em ingressos", "Cupom para usar na compra de um ingresso.", 200, 10m),
        new Recompensa(2, TipoRecompensa.Desconto, "R$ 25 de desconto em ingressos", "Cupom para usar na compra de um ingresso.", 450, 25m),
        new Recompensa(3, TipoRecompensa.IngressoCortesia, "Ingresso cortesia (até R$ 30)", "Cobre o valor de um ingresso de até R$ 30.", 600, 30m),
        new Recompensa(4, TipoRecompensa.Ativacao, "Ativação: oficina ou degustação", "Vaga em uma oficina ou degustação de um evento parceiro.", 300, 0m),
        new Recompensa(5, TipoRecompensa.Ativacao, "Ativação: visita guiada com bastidores", "Visita guiada com acesso aos bastidores de um evento parceiro.", 500, 0m)
    };

    public static Recompensa? ObterRecompensa(int id) => Recompensas.FirstOrDefault(r => r.Id == id);
}

/// <summary>Assinatura do Clube (mensal por 30 dias ou anual por 365 dias), paga pelo módulo Pagamentos.</summary>
public class AssinaturaClube
{
    public int Id { get; set; }
    public string UsuarioId { get; set; } = string.Empty;
    public PlanoClube Plano { get; set; }
    public StatusAssinaturaClube Status { get; set; } = StatusAssinaturaClube.AguardandoPagamento;
    public DateTime CriadaEm { get; set; } = DateTime.UtcNow;
    public DateTime? InicioEm { get; set; }
    public DateTime? ValidaAte { get; set; }
}

/// <summary>Extrato de pontos. O saldo é a soma dos movimentos; a Chave impede pontuar duas vezes o mesmo mês ou a mesma compra.</summary>
public class MovimentoPontos
{
    public int Id { get; set; }
    public string UsuarioId { get; set; } = string.Empty;
    public int Pontos { get; set; }
    public TipoMovimento Tipo { get; set; }
    public string Descricao { get; set; } = string.Empty;
    public string? Chave { get; set; }
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
}

/// <summary>Recompensa trocada por pontos: cupom de desconto, ingresso cortesia ou ativação em evento.</summary>
public class Resgate
{
    public int Id { get; set; }
    public string UsuarioId { get; set; } = string.Empty;
    public int RecompensaId { get; set; }
    public TipoRecompensa Tipo { get; set; }
    public string Titulo { get; set; } = string.Empty;
    public decimal Valor { get; set; }
    public int Pontos { get; set; }
    public string Codigo { get; set; } = string.Empty;
    public StatusResgate Status { get; set; } = StatusResgate.Disponivel;
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public DateTime ValidoAte { get; set; }
    public DateTime? UsadoEm { get; set; }
    public int? CompraIngressoId { get; set; }
}

/// <summary>Uso de um desconto do plano em uma compra de ingressos (10% uma vez por mês; 50% a cada 5 meses no plano anual).</summary>
public class UsoBeneficio
{
    public int Id { get; set; }
    public string UsuarioId { get; set; } = string.Empty;
    public TipoBeneficio Tipo { get; set; }
    public int CompraIngressoId { get; set; }
    public DateTime UsadoEm { get; set; } = DateTime.UtcNow;
    public bool Cancelado { get; set; }
}

public record PlanoAtualClube(InfoPlanoClube Plano, DateTime ValidaAte);

public record BeneficioStatus(TipoBeneficio Tipo, string Titulo, int Percentual, bool Disponivel, DateTime? ProximoEm, string? Motivo);

public record ResumoClube(PlanoAtualClube? Assinatura, int Saldo, IReadOnlyList<BeneficioStatus> Beneficios,
    IReadOnlyList<MovimentoPontos> Movimentos, IReadOnlyList<Resgate> Resgates);

public interface IClubeRepository
{
    Task AdicionarAssinaturaAsync(AssinaturaClube assinatura);
    Task<AssinaturaClube?> ObterAssinaturaAsync(int id);
    Task<IReadOnlyList<AssinaturaClube>> ListarAssinaturasAtivasAsync(string usuarioId, DateTime agoraUtc);
    Task<IReadOnlyList<AssinaturaClube>> ListarTodasAtivasAsync(DateTime agoraUtc);

    Task AdicionarMovimentoAsync(MovimentoPontos movimento);
    Task<bool> ExisteChaveAsync(string usuarioId, string chave);
    Task<int> SaldoAsync(string usuarioId);
    Task<IReadOnlyList<MovimentoPontos>> ListarMovimentosAsync(string usuarioId, int limite);

    Task AdicionarResgateAsync(Resgate resgate);
    Task<Resgate?> ObterResgatePorCodigoAsync(string usuarioId, string codigo);
    Task<Resgate?> ObterResgateDaCompraAsync(int compraId);
    Task<IReadOnlyList<Resgate>> ListarResgatesAsync(string usuarioId);

    Task AdicionarUsoAsync(UsoBeneficio uso);
    Task<IReadOnlyList<UsoBeneficio>> ListarUsosAsync(string usuarioId);
    Task<UsoBeneficio?> ObterUsoDaCompraAsync(int compraId);

    Task SalvarAlteracoesAsync();
}
