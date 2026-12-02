using System.Globalization;
using System.Security.Cryptography;
using TechFlow.Eventos.Core.Compartilhado;
using TechFlow.Eventos.Core.Ingressos;
using TechFlow.Eventos.Core.Pagamentos;

namespace TechFlow.Eventos.Core.Clube;

/// <summary>Regras de datas e pontuação compartilhadas pelo serviço e pelos handlers de pagamento (que não podem depender do serviço).</summary>
public static class RegrasClube
{
    /// <summary>Brasília (UTC-3): o mês dos benefícios e dos pontos é o mês civil local.</summary>
    public static DateTime Local(DateTime utc) => utc.AddHours(-3);

    public static string Mes(DateTime utc) => Local(utc).ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static async Task<PlanoAtualClube?> PlanoAtualAsync(IClubeRepository repo, string usuarioId, DateTime agoraUtc)
    {
        var ativa = (await repo.ListarAssinaturasAtivasAsync(usuarioId, agoraUtc))
            .OrderByDescending(a => (int)a.Plano).ThenByDescending(a => a.ValidaAte).FirstOrDefault();
        var info = ativa is null ? null : CatalogoClube.Obter(ativa.Plano);
        return ativa is null || info is null || ativa.ValidaAte is null ? null : new PlanoAtualClube(info, ativa.ValidaAte.Value);
    }

    /// <summary>Credita os pontos do mês (uma vez só, pela Chave).</summary>
    public static async Task CreditarMesAsync(IClubeRepository repo, string usuarioId, InfoPlanoClube plano, string mes)
    {
        var chave = $"mensal:{mes}";
        if (await repo.ExisteChaveAsync(usuarioId, chave)) return;
        await repo.AdicionarMovimentoAsync(new MovimentoPontos
        {
            UsuarioId = usuarioId, Pontos = plano.PontosPorMes, Tipo = TipoMovimento.Mensal, Chave = chave,
            Descricao = $"Pontos do mês ({plano.Nome})"
        });
    }

    public static async Task PontuarCompraAsync(IClubeRepository repo, string usuarioId, decimal valorPago, string referencia, string descricao, DateTime agoraUtc)
    {
        var plano = await PlanoAtualAsync(repo, usuarioId, agoraUtc);
        if (plano is null) return;

        var pontos = (int)Math.Floor((double)valorPago * plano.Plano.PontosPorReal);
        var chave = $"compra:{referencia}";
        if (pontos <= 0 || await repo.ExisteChaveAsync(usuarioId, chave)) return;

        await repo.AdicionarMovimentoAsync(new MovimentoPontos
        {
            UsuarioId = usuarioId, Pontos = pontos, Tipo = TipoMovimento.Compra, Chave = chave, Descricao = descricao
        });
    }
}

public class ClubeService
{
    private readonly IClubeRepository _repo;
    private readonly PagamentoService _pagamentos;

    public ClubeService(IClubeRepository repo, PagamentoService pagamentos)
    {
        _repo = repo;
        _pagamentos = pagamentos;
    }

    public async Task<Pagamento> ContratarAsync(string usuarioId, string usuarioNome, PlanoClube plano)
    {
        var info = CatalogoClube.Obter(plano) ?? throw new RegraDeNegocioException(TipoErro.Invalido, "Plano inválido.");
        if (!_pagamentos.Habilitado) throw new RegraDeNegocioException(TipoErro.Indisponivel, "As assinaturas ainda não estão ativadas nesta plataforma.");

        var assinatura = new AssinaturaClube { UsuarioId = usuarioId, Plano = plano };
        await _repo.AdicionarAssinaturaAsync(assinatura);
        await _repo.SalvarAlteracoesAsync();

        return await _pagamentos.CriarAsync(TipoPagamento.Clube, assinatura.Id, usuarioId, usuarioNome, info.Preco,
            $"{info.Nome}: {info.Dias} dias");
    }

    public async Task<ResumoClube> ResumoAsync(string usuarioId)
    {
        var agora = DateTime.UtcNow;
        var plano = await RegrasClube.PlanoAtualAsync(_repo, usuarioId, agora);
        var usos = (await _repo.ListarUsosAsync(usuarioId)).Where(u => !u.Cancelado).ToList();
        return new ResumoClube(plano, await _repo.SaldoAsync(usuarioId), CalcularBeneficios(plano, usos, agora),
            await _repo.ListarMovimentosAsync(usuarioId, 30), await _repo.ListarResgatesAsync(usuarioId));
    }

    private static IReadOnlyList<BeneficioStatus> CalcularBeneficios(PlanoAtualClube? plano, IReadOnlyList<UsoBeneficio> usos, DateTime agora)
    {
        var lista = new List<BeneficioStatus>();
        var hoje = RegrasClube.Local(agora).Date;
        var inicioProximoMes = new DateTime(hoje.Year, hoje.Month, 1).AddMonths(1);

        // 10%: um evento por mês civil.
        var usou10 = usos.Any(u => u.Tipo == TipoBeneficio.Desconto10 && RegrasClube.Mes(u.UsadoEm) == RegrasClube.Mes(agora));
        lista.Add(new BeneficioStatus(TipoBeneficio.Desconto10, "10% de desconto em um evento por mês", CatalogoClube.PercentualDesconto10,
            plano is not null && !usou10, usou10 ? inicioProximoMes : null,
            plano is null ? "Exige assinatura ativa do Clube." : usou10 ? "Já usado neste mês." : null));

        // 50%: um evento a cada 5 meses, só no plano anual.
        if (plano is null || plano.Plano.TemDesconto50)
        {
            var ultimo = usos.Where(u => u.Tipo == TipoBeneficio.Desconto50).OrderByDescending(u => u.UsadoEm).FirstOrDefault();
            DateTime? liberaEm = ultimo is null ? null : RegrasClube.Local(ultimo.UsadoEm).Date.AddMonths(CatalogoClube.MesesEntreDesconto50);
            var disponivel = plano is not null && (liberaEm is null || liberaEm <= hoje);
            lista.Add(new BeneficioStatus(TipoBeneficio.Desconto50, "50% de desconto em um evento a cada 5 meses", CatalogoClube.PercentualDesconto50,
                disponivel, disponivel ? null : liberaEm,
                plano is null ? "Exclusivo do plano anual." : disponivel ? null : "Disponível novamente na data indicada."));
        }

        return lista;
    }

    // ---------- Descontos em ingressos ----------
    public async Task<DescontoCalculado?> CalcularDescontoAsync(string usuarioId, PedidoDesconto pedido, decimal subtotal, decimal precoUnitario)
    {
        var temBeneficio = !string.IsNullOrWhiteSpace(pedido.Beneficio);
        var temCupom = !string.IsNullOrWhiteSpace(pedido.Cupom);
        if (!temBeneficio && !temCupom) return null;
        if (temBeneficio && temCupom) throw new RegraDeNegocioException(TipoErro.Invalido, "Use um desconto por compra: do plano ou um cupom.");

        var agora = DateTime.UtcNow;
        if (temBeneficio)
        {
            var tipo = pedido.Beneficio switch
            {
                "10" => TipoBeneficio.Desconto10,
                "50" => TipoBeneficio.Desconto50,
                _ => throw new RegraDeNegocioException(TipoErro.Invalido, "Desconto inválido.")
            };

            var plano = await RegrasClube.PlanoAtualAsync(_repo, usuarioId, agora)
                        ?? throw new RegraDeNegocioException(TipoErro.NaoPermitido, "Os descontos exigem uma assinatura ativa do Clube.");
            var usos = (await _repo.ListarUsosAsync(usuarioId)).Where(u => !u.Cancelado).ToList();
            var status = CalcularBeneficios(plano, usos, agora).FirstOrDefault(b => b.Tipo == tipo)
                         ?? throw new RegraDeNegocioException(TipoErro.NaoPermitido, "Este desconto não faz parte do seu plano.");
            if (!status.Disponivel) throw new RegraDeNegocioException(TipoErro.Conflito, status.Motivo ?? "Este desconto não está disponível agora.");

            var valor = decimal.Round(subtotal * status.Percentual / 100m, 2);
            return new DescontoCalculado(tipo == TipoBeneficio.Desconto10 ? "b10" : "b50", valor, $"Clube: {status.Percentual}% de desconto");
        }

        var codigo = pedido.Cupom!.Trim().ToUpperInvariant();
        var resgate = await _repo.ObterResgatePorCodigoAsync(usuarioId, codigo);
        if (resgate is null || resgate.Tipo == TipoRecompensa.Ativacao) throw new RegraDeNegocioException(TipoErro.NaoEncontrado, "Cupom não encontrado.");
        if (resgate.Status != StatusResgate.Disponivel) throw new RegraDeNegocioException(TipoErro.Conflito, "Este cupom já foi usado.");
        if (resgate.ValidoAte < agora) throw new RegraDeNegocioException(TipoErro.Conflito, "Este cupom venceu.");

        var abatimento = resgate.Tipo == TipoRecompensa.IngressoCortesia ? Math.Min(precoUnitario, resgate.Valor) : Math.Min(subtotal, resgate.Valor);
        return new DescontoCalculado($"cupom:{resgate.Codigo}", decimal.Round(abatimento, 2), $"Cupom {resgate.Codigo}: {resgate.Titulo}");
    }

    public async Task RegistrarUsoAsync(string usuarioId, int compraId, DescontoCalculado desconto)
    {
        if (desconto.Chave is "b10" or "b50")
        {
            await _repo.AdicionarUsoAsync(new UsoBeneficio
            {
                UsuarioId = usuarioId, CompraIngressoId = compraId,
                Tipo = desconto.Chave == "b10" ? TipoBeneficio.Desconto10 : TipoBeneficio.Desconto50
            });
        }
        else if (desconto.Chave.StartsWith("cupom:", StringComparison.Ordinal))
        {
            var resgate = await _repo.ObterResgatePorCodigoAsync(usuarioId, desconto.Chave["cupom:".Length..]);
            if (resgate is not null)
            {
                resgate.Status = StatusResgate.Usado;
                resgate.UsadoEm = DateTime.UtcNow;
                resgate.CompraIngressoId = compraId;
            }
        }

        await _repo.SalvarAlteracoesAsync();
    }

    /// <summary>Compra cancelada sem pagamento: o desconto do plano e o cupom voltam a ficar disponíveis.</summary>
    public async Task LiberarAsync(int compraId)
    {
        var uso = await _repo.ObterUsoDaCompraAsync(compraId);
        if (uso is not null) uso.Cancelado = true;

        var resgate = await _repo.ObterResgateDaCompraAsync(compraId);
        if (resgate is not null)
        {
            resgate.Status = StatusResgate.Disponivel;
            resgate.UsadoEm = null;
            resgate.CompraIngressoId = null;
        }

        await _repo.SalvarAlteracoesAsync();
    }

    // ---------- Pontos ----------
    public async Task<Resgate> ResgatarAsync(string usuarioId, int recompensaId)
    {
        var recompensa = CatalogoClube.ObterRecompensa(recompensaId) ?? throw new RegraDeNegocioException(TipoErro.NaoEncontrado, "Recompensa não encontrada.");
        var agora = DateTime.UtcNow;
        if (await RegrasClube.PlanoAtualAsync(_repo, usuarioId, agora) is null)
        {
            throw new RegraDeNegocioException(TipoErro.NaoPermitido, "Para trocar pontos, é preciso ter uma assinatura ativa do Clube. Seus pontos ficam guardados.");
        }

        var saldo = await _repo.SaldoAsync(usuarioId);
        if (saldo < recompensa.Pontos) throw new RegraDeNegocioException(TipoErro.Conflito, $"Saldo insuficiente: você tem {saldo} pontos e esta recompensa custa {recompensa.Pontos}.");

        var resgate = new Resgate
        {
            UsuarioId = usuarioId, RecompensaId = recompensa.Id, Tipo = recompensa.Tipo, Titulo = recompensa.Titulo, Valor = recompensa.Valor,
            Pontos = recompensa.Pontos, Codigo = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)), ValidoAte = agora.AddDays(CatalogoClube.ValidadeResgateDias)
        };
        await _repo.AdicionarResgateAsync(resgate);
        await _repo.AdicionarMovimentoAsync(new MovimentoPontos
        {
            UsuarioId = usuarioId, Pontos = -recompensa.Pontos, Tipo = TipoMovimento.Resgate, Chave = $"resgate:{resgate.Codigo}",
            Descricao = $"Resgate: {recompensa.Titulo}"
        });
        await _repo.SalvarAlteracoesAsync();
        return resgate;
    }

    /// <summary>
    /// Pontuação mensal: credita, para cada assinatura ativa, os pontos de cada mês desde o início até o mês atual que ainda não foram creditados.
    /// Pode rodar quantas vezes quiser: a Chave de cada mês garante que não há pontos em duplicidade.
    /// </summary>
    public async Task<int> CreditarPontosMensaisAsync(DateTime agoraUtc)
    {
        var creditos = 0;
        var assinaturas = (await _repo.ListarTodasAtivasAsync(agoraUtc)).OrderByDescending(a => (int)a.Plano);
        foreach (var a in assinaturas)
        {
            var info = CatalogoClube.Obter(a.Plano);
            if (info is null || a.InicioEm is null || a.ValidaAte is null) continue;

            var fim = a.ValidaAte.Value < agoraUtc ? a.ValidaAte.Value : agoraUtc;
            var mes = new DateTime(RegrasClube.Local(a.InicioEm.Value).Year, RegrasClube.Local(a.InicioEm.Value).Month, 1);
            var ultimo = new DateTime(RegrasClube.Local(fim).Year, RegrasClube.Local(fim).Month, 1);
            for (var i = 0; mes <= ultimo && i < 14; mes = mes.AddMonths(1), i++)
            {
                var chave = $"mensal:{mes:yyyy-MM}";
                if (await _repo.ExisteChaveAsync(a.UsuarioId, chave)) continue;
                await RegrasClube.CreditarMesAsync(_repo, a.UsuarioId, info, mes.ToString("yyyy-MM", CultureInfo.InvariantCulture));
                creditos++;
            }
        }

        if (creditos > 0) await _repo.SalvarAlteracoesAsync();
        return creditos;
    }
}

/// <summary>Liga o serviço do Clube ao módulo de Ingressos sem que os ingressos conheçam o Clube.</summary>
public class DescontoIngressoClube : IDescontoIngresso
{
    private readonly ClubeService _clube;

    public DescontoIngressoClube(ClubeService clube) => _clube = clube;

    public Task<DescontoCalculado?> CalcularAsync(string usuarioId, PedidoDesconto pedido, decimal subtotal, decimal precoUnitario) =>
        _clube.CalcularDescontoAsync(usuarioId, pedido, subtotal, precoUnitario);

    public Task RegistrarUsoAsync(string usuarioId, int compraId, DescontoCalculado desconto) => _clube.RegistrarUsoAsync(usuarioId, compraId, desconto);

    public Task LiberarAsync(int compraId) => _clube.LiberarAsync(compraId);
}

/// <summary>Pagamento do Clube confirmado: a assinatura fica ativa (somando o que restar do mesmo plano) e o primeiro mês de pontos é creditado.</summary>
public class ClubePagamentoHandler : IPagamentoConfirmadoHandler
{
    private readonly IClubeRepository _repo;

    public ClubePagamentoHandler(IClubeRepository repo) => _repo = repo;

    public TipoPagamento Tipo => TipoPagamento.Clube;

    public async Task AoConfirmarAsync(Pagamento pagamento, CancellationToken ct = default)
    {
        var assinatura = await _repo.ObterAssinaturaAsync(pagamento.AlvoId);
        var info = assinatura is null ? null : CatalogoClube.Obter(assinatura.Plano);
        if (assinatura is null || info is null || assinatura.Status == StatusAssinaturaClube.Ativa) return;

        var agora = DateTime.UtcNow;
        var restante = (await _repo.ListarAssinaturasAtivasAsync(assinatura.UsuarioId, agora))
            .Where(a => a.Plano == assinatura.Plano && a.ValidaAte.HasValue)
            .Select(a => a.ValidaAte!.Value)
            .DefaultIfEmpty(agora)
            .Max();

        assinatura.Status = StatusAssinaturaClube.Ativa;
        assinatura.InicioEm = agora;
        assinatura.ValidaAte = (restante > agora ? restante : agora).AddDays(info.Dias);
        await RegrasClube.CreditarMesAsync(_repo, assinatura.UsuarioId, info, RegrasClube.Mes(agora));
    }
}

/// <summary>Compras pagas (produtos e ingressos) rendem pontos a quem está com o Clube ativo. Uma instância é registrada para cada tipo de pagamento.</summary>
public class PontosPorCompraHandler : IPagamentoConfirmadoHandler
{
    private readonly IClubeRepository _repo;

    public PontosPorCompraHandler(IClubeRepository repo, TipoPagamento tipo)
    {
        _repo = repo;
        Tipo = tipo;
    }

    public TipoPagamento Tipo { get; }

    public Task AoConfirmarAsync(Pagamento pagamento, CancellationToken ct = default) =>
        RegrasClube.PontuarCompraAsync(_repo, pagamento.UsuarioId, pagamento.Valor, pagamento.Referencia, $"Pontos da compra: {pagamento.Descricao}", DateTime.UtcNow);
}
