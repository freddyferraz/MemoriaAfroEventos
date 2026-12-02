/* Meus pontos: saldo, benefícios, recompensas, cupons e extrato (exige conta). */
(function () {
    const el = (id) => document.getElementById(id);
    const tiposRec = { 1: "Cupom de desconto", 2: "Ingresso cortesia", 3: "Ativação em evento" };
    let catalogo = [];

    function beneficio(b) {
        const quando = b.proximoEm ? ` Volta em ${Loja.data(b.proximoEm)}.` : "";
        return `<div class="beneficio ${b.disponivel ? "" : "indisponivel"}">
            <span class="chip-status ${b.disponivel ? "" : "alerta"}">${b.disponivel ? "Disponível" : "Indisponível"}</span>
            <h3 style="margin:6px 0 2px">${escapeHtml(b.titulo)}</h3>
            <p class="ev-meta" style="margin:0">${b.disponivel ? "Escolha o desconto na compra do ingresso de um evento." : escapeHtml(b.motivo || "")}${quando}</p></div>`;
    }

    function cupom(r) {
        const usado = r.status === 2, vencido = !usado && new Date(r.validoAte) < new Date();
        const estado = usado ? `Usado em ${Loja.data(r.usadoEm)}` : vencido ? "Vencido" : `Válido até ${Loja.data(r.validoAte)}`;
        const uso = r.tipo === 3 ? "Apresente este código na ativação do evento parceiro." : "Informe o código na compra do ingresso.";
        return `<div class="cupom"><div><strong>${escapeHtml(r.titulo)}</strong><div class="ev-meta">${escapeHtml(uso)}</div></div>
            <div style="text-align:right"><code>${escapeHtml(r.codigo)}</code><div class="ev-meta">${estado}</div></div></div>`;
    }

    function render(m) {
        const ativo = !!m.assinatura;
        const topo = ativo
            ? `<div class="cota"><div class="saldo">${m.saldo} <small>pontos</small></div>
                Plano <strong>${escapeHtml(m.assinatura.plano.nome)}</strong>, válido até ${Loja.data(m.assinatura.validaAte)}. <a href="clube.html">Renovar ou mudar de plano</a></div>`
            : `<div class="aviso"><strong>Você ainda não tem o Clube ativo.</strong> Seus pontos (${m.saldo}) ficam guardados, mas descontos e trocas exigem uma assinatura. <a href="clube.html">Conhecer os planos</a></div>`;

        const recompensas = catalogo.map((r) => {
            const pode = ativo && m.saldo >= r.pontos;
            return `<div class="recompensa-card"><span class="chip-status">${tiposRec[r.tipo]}</span>
                <h3 style="margin:0">${escapeHtml(r.titulo)}</h3><p class="ev-meta" style="margin:0">${escapeHtml(r.descricao)}</p>
                <span class="pts">${r.pontos} pontos</span>
                <button class="btn ${pode ? "btn-primary" : "btn-outline"} btn-small" data-recompensa="${r.id}" ${pode ? "" : "disabled"}>${!ativo ? "Exige o Clube" : pode ? "Trocar" : "Faltam " + (r.pontos - m.saldo)}</button></div>`;
        }).join("");

        const extrato = m.movimentos.length
            ? `<ul class="extrato" style="list-style:none;padding:0;margin:0">${m.movimentos.map((x) =>
                `<li><span>${escapeHtml(x.descricao)} <span class="ev-meta">(${Loja.data(x.criadoEm)})</span></span><span class="${x.pontos > 0 ? "mais" : "menos"}">${x.pontos > 0 ? "+" : ""}${x.pontos}</span></li>`).join("")}</ul>`
            : EventosUI.vazio("Ainda não há movimentos de pontos.");

        el("conteudo").innerHTML = `${topo}
            <h2>Benefícios do mês</h2><div class="planos-grid">${m.beneficios.map(beneficio).join("")}</div>
            <h2 style="margin-top:32px">Trocar pontos</h2><div class="planos-grid">${recompensas}</div>
            <h2 style="margin-top:32px">Meus cupons e ativações</h2>${m.resgates.length ? m.resgates.map(cupom).join("") : EventosUI.vazio("Você ainda não trocou pontos.")}
            <h2 style="margin-top:32px">Extrato</h2>${extrato}`;
    }

    async function carregar() {
        if (!Session.logado()) { el("conteudo").innerHTML = Loja.convidarLogin("Entre para ver seus pontos e benefícios."); return; }
        try {
            if (!catalogo.length) catalogo = (await Api.planosClube()).recompensas;
            render(await Api.minhaClube());
        } catch (e) { el("conteudo").innerHTML = EventosUI.vazio(escapeHtml(e.message)); }
    }

    document.addEventListener("DOMContentLoaded", () => {
        carregar();
        el("conteudo").addEventListener("click", async (ev) => {
            const b = ev.target.closest("[data-recompensa]");
            if (!b) return;
            b.disabled = true;
            try { const r = await Api.resgatar(Number(b.dataset.recompensa)); mostrarToast(`Troca feita! Código ${r.codigo}`); carregar(); }
            catch (e) { mostrarToast(e.message, "erro"); b.disabled = false; }
        });
    });
})();
