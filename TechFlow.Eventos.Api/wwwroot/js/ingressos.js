/* Compra de ingressos na página do evento (exige conta; evento gratuito gera o ingresso na hora).
   Quem tem o Clube pode aplicar o desconto do plano ou um cupom resgatado com pontos. */
(function () {
    const q = (id) => document.getElementById(id);

    document.addEventListener("evento-carregado", async (ev) => {
        const e = ev.detail;
        const alvo = q("extra-ingressos");
        if (!alvo || e.data < EventosUI.iso(new Date())) return; // evento que já passou não vende ingresso

        const preco = e.gratuito ? "Entrada gratuita" : `${Loja.moeda(e.preco)} por ingresso`;
        if (!Session.logado()) {
            alvo.innerHTML = `<section class="extra"><h2>Ingressos</h2><p><strong>${preco}</strong></p>${Loja.convidarLogin("Para garantir o seu ingresso pela plataforma, é preciso ter uma conta.")}</section>`;
            return;
        }

        const opcoes = Array.from({ length: 10 }, (_, i) => `<option value="${i + 1}">${i + 1}</option>`).join("");
        alvo.innerHTML = `
            <section class="extra">
                <h2>Ingressos</h2>
                <p><strong>${preco}</strong></p>
                <form id="form-ingresso">
                    <div class="compra-ingresso">
                        <div class="form-field" style="margin:0"><label for="ing-qtd">Quantidade</label><select id="ing-qtd">${opcoes}</select></div>
                        <div id="ing-total" style="font-weight:700"></div>
                        <button type="submit" class="btn btn-primary" id="ing-btn">${e.gratuito ? "Reservar ingresso gratuito" : "Comprar ingresso"}</button>
                    </div>
                    <div id="ing-desc"></div>
                </form>
                <p class="form-hint">Venda de ingressos em modo de demonstração: o pagamento é simulado e nenhum valor real é cobrado.</p>
                <p class="erro-form" id="ing-erro" role="alert"></p>
                <div id="ing-ok"></div>
            </section>`;

        // Descontos disponíveis (só em evento pago): benefícios do plano e cupons.
        let descontos = [];
        if (!e.gratuito) {
            try {
                const m = await Api.minhaClube();
                descontos = [
                    ...m.beneficios.filter((b) => b.disponivel).map((b) => ({ valor: `b${b.tipo}`, rotulo: `Clube: ${b.percentual}% de desconto (${b.tipo === "10" ? "um evento por mês" : "um evento a cada 5 meses"})`, percentual: b.percentual })),
                    ...m.resgates.filter((r) => r.status === 1 && r.tipo !== 3 && new Date(r.validoAte) > new Date())
                        .map((r) => ({ valor: `c${r.codigo}`, rotulo: `Cupom ${r.codigo}: ${r.titulo}`, cupom: r })),
                ];
                q("ing-desc").innerHTML = descontos.length
                    ? `<fieldset class="desconto-opcoes"><legend><strong>Desconto</strong></legend>
                        <label><input type="radio" name="desc" value="" checked /> Sem desconto</label>
                        ${descontos.map((d) => `<label><input type="radio" name="desc" value="${escapeHtml(d.valor)}" /> ${escapeHtml(d.rotulo)}</label>`).join("")}</fieldset>`
                    : `<p class="form-hint">Quer pagar menos? No <a href="clube.html">Clube</a> há 10% de desconto em um evento por mês, 50% de desconto a cada 5 meses no plano anual e pontos para trocar por cupons.</p>`;
            } catch { /* sem o módulo do Clube, vale o preço cheio */ }
        }

        const escolhido = () => descontos.find((d) => d.valor === document.querySelector('input[name="desc"]:checked')?.value);
        const calcular = () => {
            const n = Number(q("ing-qtd").value);
            const subtotal = e.preco * n;
            const d = escolhido();
            let abate = 0;
            if (d?.percentual) abate = subtotal * d.percentual / 100;
            else if (d?.cupom) abate = d.cupom.tipo === 2 ? Math.min(e.preco, d.cupom.valor) : Math.min(subtotal, d.cupom.valor);
            return { subtotal, abate, total: Math.max(0, subtotal - abate) };
        };
        const atualizar = () => {
            if (e.gratuito) { q("ing-total").textContent = ""; return; }
            const c = calcular();
            q("ing-total").textContent = c.abate > 0 ? `Total: ${Loja.moeda(c.total)} (desconto de ${Loja.moeda(c.abate)})` : `Total: ${Loja.moeda(c.total)}`;
        };
        atualizar();
        q("form-ingresso").addEventListener("change", atualizar);

        q("form-ingresso").addEventListener("submit", async (x) => {
            x.preventDefault();
            q("ing-erro").textContent = "";
            q("ing-btn").disabled = true;
            const d = escolhido();
            try {
                const r = await Api.comprarIngresso({
                    eventoId: e.id, quantidade: Number(q("ing-qtd").value),
                    beneficio: d?.percentual ? String(d.percentual) : null, cupom: d?.cupom ? d.cupom.codigo : null,
                });
                if (r.gratuito) {
                    q("form-ingresso").hidden = true;
                    q("ing-ok").innerHTML = '<div class="msg-box"><h3>Ingresso reservado</h3><p>Seu código de entrada está em “Meus ingressos”.</p><a class="btn btn-primary" href="meus-ingressos.html">Ver meus ingressos</a></div>';
                } else {
                    location.href = r.urlPagamento;
                }
            } catch (err) {
                q("ing-erro").textContent = err.status === 429 ? "Muitas tentativas. Tente novamente mais tarde." : err.message;
                q("ing-btn").disabled = false;
            }
        });
    });
})();
