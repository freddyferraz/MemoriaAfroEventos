using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TechFlow.Eventos.Core.Clube;
using TechFlow.Eventos.Core.Compartilhado;

namespace TechFlow.Eventos.Api.Controllers;

public class AssinarClubeDto
{
    [Range(1, 2)] public int Plano { get; set; }
}

public class ResgatarDto
{
    [Range(1, int.MaxValue)] public int RecompensaId { get; set; }
}

/// <summary>Clube de benefícios: assinatura mensal ou anual, desconto em ingressos, pontos de fidelidade e resgates. Ver o programa é público; assinar e usar exigem conta.</summary>
[ApiController]
[Route("api/[controller]")]
public class ClubeController : ControllerBase
{
    private readonly ClubeService _clube;

    public ClubeController(ClubeService clube) => _clube = clube;

    private string UsuarioId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
    private string UsuarioNome => User.FindFirst("nomeCompleto")?.Value ?? "Assinante";

    /// <summary>Planos, regras e catálogo de recompensas (público).</summary>
    [HttpGet("planos")]
    [AllowAnonymous]
    public IActionResult Planos() => Ok(new
    {
        planos = CatalogoClube.Planos.Select(p => new
        {
            id = (int)p.Id, p.Nome, p.Preco, p.Dias, p.PrecoPorMes, p.PontosPorMes, p.PontosPorReal, desconto50 = p.TemDesconto50, p.Beneficios
        }),
        recompensas = CatalogoClube.Recompensas.Select(r => new { r.Id, tipo = (int)r.Tipo, r.Titulo, r.Descricao, r.Pontos, r.Valor }),
        regras = new
        {
            percentual10 = CatalogoClube.PercentualDesconto10, percentual50 = CatalogoClube.PercentualDesconto50,
            mesesEntreDesconto50 = CatalogoClube.MesesEntreDesconto50, validadeResgateDias = CatalogoClube.ValidadeResgateDias
        }
    });

    /// <summary>Situação da pessoa logada: assinatura, saldo de pontos, benefícios do mês, extrato e cupons.</summary>
    [HttpGet("minha")]
    [Authorize]
    public async Task<IActionResult> Minha()
    {
        var r = await _clube.ResumoAsync(UsuarioId);
        return Ok(new
        {
            assinatura = r.Assinatura is null ? null : new { plano = new { id = (int)r.Assinatura.Plano.Id, r.Assinatura.Plano.Nome }, validaAte = r.Assinatura.ValidaAte },
            r.Saldo,
            beneficios = r.Beneficios.Select(b => new { tipo = b.Tipo == TipoBeneficio.Desconto10 ? "10" : "50", b.Titulo, b.Percentual, b.Disponivel, b.ProximoEm, b.Motivo }),
            movimentos = r.Movimentos.Select(m => new { m.Pontos, tipo = (int)m.Tipo, m.Descricao, m.CriadoEm }),
            resgates = r.Resgates.Select(x => new { x.Id, x.Codigo, tipo = (int)x.Tipo, x.Titulo, x.Valor, x.Pontos, status = (int)x.Status, x.CriadoEm, x.ValidoAte, x.UsadoEm })
        });
    }

    /// <summary>Contrata (ou renova) o Clube e devolve o link do pagamento.</summary>
    [HttpPost("assinar")]
    [Authorize]
    [EnableRateLimiting("loja")]
    public async Task<IActionResult> Assinar(AssinarClubeDto dto)
    {
        try
        {
            var pagamento = await _clube.ContratarAsync(UsuarioId, UsuarioNome, (PlanoClube)dto.Plano);
            return StatusCode(StatusCodes.Status201Created, new { referencia = pagamento.Referencia, urlPagamento = pagamento.UrlPagamento });
        }
        catch (RegraDeNegocioException ex) { return this.Responder(ex); }
    }

    /// <summary>Troca pontos por uma recompensa (cupom de desconto, ingresso cortesia ou ativação em evento).</summary>
    [HttpPost("resgatar")]
    [Authorize]
    [EnableRateLimiting("loja")]
    public async Task<IActionResult> Resgatar(ResgatarDto dto)
    {
        try
        {
            var r = await _clube.ResgatarAsync(UsuarioId, dto.RecompensaId);
            return StatusCode(StatusCodes.Status201Created, new { r.Codigo, r.Titulo, r.ValidoAte });
        }
        catch (RegraDeNegocioException ex) { return this.Responder(ex); }
    }
}
