/* Clube de benefícios: planos, regras de pontos e recompensas (público); assinar exige conta. */
(function () {
    const el = (id) => document.getElementById(id);
    let minha = null;
    const numero = (n) => Number(n).toLocaleString("pt-BR", { maximumFractionDigits: 1 });

    function cartaoPlano(p) {
        const eAtual = minha?.assinatura?.plano.id === p.id;
        const cobranca = p.id === 2
            ? `Cobrança de ${Loja.moeda(p.preco)} por ano. No cartão de crédito, dá 12 x ${Loja.moeda(p.precoPorMes)}.`
            : `Cobrança de ${Loja.moeda(p.preco)} a cada ${p.dias} dias.`;
        const botao = !Session.logado()
            ? '<a class="btn btn-outline" href="login.html">Entrar para assinar</a>'
            : `<button class="btn btn-primary" data-plano="${p.id}">${eAtual ? "Renovar" : "Assinar o " + escapeHtml(p.nome)}</button>`;
        return `
            <div class="plano-card ${eAtual ? "atual" : ""}">
                <h3>${escapeHtml(p.nome)} ${eAtual ? '<span class="chip-status">Seu plano</span>' : ""}</h3>
                <div class="plano-preco">${Loja.moeda(p.precoPorMes)} <small>por mês</small></div>
                <p class="ev-meta" style="margin:0">${cobranca}</p>
                <ul>${p.beneficios.map((b) => `<li>${escapeHtml(b)}</li>`).join("")}</ul>
                ${botao}
            </div>`;
    }

    document.addEventListener("DOMContentLoaded", async () => {
        try {
            const dados = await Api.planosClube();
            if (Session.logado()) { try { minha = await Api.minhaClube(); } catch { minha = null; } }

            if (minha?.assinatura) {
                el("meu-clube").innerHTML = `<div class="cota">Seu plano: <strong>${escapeHtml(minha.assinatura.plano.nome)}</strong>, válido até ${Loja.data(minha.assinatura.validaAte)}.
                    Saldo: <strong>${minha.saldo} pontos</strong>. <a href="meus-pontos.html">Ver meus pontos e benefícios</a></div>`;
            }

            el("planos").innerHTML = dados.planos.map(cartaoPlano).join("");
            const a = dados.planos.find((p) => p.id === 2), m = dados.planos.find((p) => p.id === 1);
            el("regras-pontos").innerHTML = `
                <li>Todo mês você ganha pontos: ${m.pontosPorMes} no mensal e ${a.pontosPorMes} no anual.</li>
                <li>Compras de ingressos e produtos também rendem pontos: ${numero(m.pontosPorReal)} ponto por R$ 1 no mensal e ${numero(a.pontosPorReal)} no anual.</li>
                <li>Cada compra de ingressos pode usar um desconto: ${dados.regras.percentual10}% em um evento por mês (os dois planos)${a ? ` e ${dados.regras.percentual50}% em um evento a cada ${dados.regras.mesesEntreDesconto50} meses (plano anual)` : ""}.</li>
                <li>Cupons e ativações resgatados valem por ${dados.regras.validadeResgateDias} dias.</li>`;
            const tipos = { 1: "Desconto", 2: "Ingresso", 3: "Ativação em evento" };
            el("recompensas").innerHTML = dados.recompensas.map((r) => `
                <div class="recompensa-card">
                    <span class="chip-status">${tipos[r.tipo]}</span>
                    <h3 style="margin:0">${escapeHtml(r.titulo)}</h3>
                    <p class="ev-meta" style="margin:0">${escapeHtml(r.descricao)}</p>
                    <span class="pts">${r.pontos} pontos</span>
                </div>`).join("");
        } catch { el("planos").innerHTML = EventosUI.vazio("Não foi possível carregar o Clube."); }

        el("planos").addEventListener("click", async (ev) => {
            const botao = ev.target.closest("[data-plano]");
            if (!botao) return;
            botao.disabled = true;
            try { const r = await Api.assinarClube(Number(botao.dataset.plano)); location.href = r.urlPagamento; }
            catch (e) { mostrarToast(e.message, "erro"); botao.disabled = false; }
        });
    });
})();
