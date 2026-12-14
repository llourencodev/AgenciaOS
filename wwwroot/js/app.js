// ── SIDEBAR MOBILE ─────────────────────────────
const sidebar   = document.getElementById('sidebar');
const backdrop  = document.getElementById('sidebarBackdrop');
const toggleBtn = document.getElementById('sidebarToggle');

toggleBtn?.addEventListener('click', () => {
    sidebar.classList.toggle('open');
    backdrop.classList.toggle('show');
});
backdrop?.addEventListener('click', () => {
    sidebar.classList.remove('open');
    backdrop.classList.remove('show');
});

// ── SIDEBAR: RECOLHER/EXPANDIR SEÇÕES ─────────
// Cada título de seção (Gestão, Financeiro...) ganha uma seta que recolhe os itens.
// O estado fica salvo no navegador; a seção da página atual sempre abre.
(function () {
    const CHAVE = 'sidebar-secoes-recolhidas';
    let recolhidas;
    try { recolhidas = JSON.parse(localStorage.getItem(CHAVE) || '[]'); } catch { recolhidas = []; }
    if (!Array.isArray(recolhidas)) recolhidas = [];

    document.querySelectorAll('.sidebar-nav .nav-group').forEach((grupo, i) => {
        const rotulo = grupo.querySelector(':scope > .nav-group-label');
        if (!rotulo) return;
        const itens = document.createElement('div');
        itens.className = 'nav-group-items';
        itens.id = 'nav-group-items-' + i;
        [...grupo.children].filter(el => el !== rotulo).forEach(el => itens.appendChild(el));
        if (!itens.children.length) return;
        grupo.appendChild(itens);

        const nome = rotulo.textContent.trim();
        const botao = document.createElement('button');
        botao.type = 'button';
        botao.className = 'nav-group-label nav-group-toggle';
        botao.setAttribute('aria-controls', itens.id);
        botao.innerHTML = '<span></span><i class="bi bi-chevron-down nav-group-seta" aria-hidden="true"></i>';
        botao.firstChild.textContent = nome;
        rotulo.replaceWith(botao);

        const definir = (recolher) => {
            grupo.classList.toggle('recolhido', recolher);
            botao.setAttribute('aria-expanded', String(!recolher));
            botao.title = recolher ? 'Mostrar itens de ' + nome : 'Recolher ' + nome;
        };
        definir(recolhidas.includes(nome) && !itens.querySelector('.active'));

        botao.addEventListener('click', () => {
            const recolher = !grupo.classList.contains('recolhido');
            definir(recolher);
            recolhidas = recolhidas.filter(n => n !== nome);
            if (recolher) recolhidas.push(nome);
            try { localStorage.setItem(CHAVE, JSON.stringify(recolhidas)); } catch { }
        });
    });
})();

// ── TOAST ──────────────────────────────────────
// Sucesso some sozinho; erro fica até o usuário fechar
document.querySelectorAll('.toast-notification').forEach(toast => {
    toast.querySelector('.toast-fechar')?.addEventListener('click', () => toast.classList.remove('show'));
    if (toast.dataset.autoHide === 'true') setTimeout(() => toast.classList.remove('show'), 4500);
});

// ── NOTIFICATIONS ──────────────────────────────
async function carregarNotificacoes() {
    try {
        const res  = await fetch('/Notificacoes/Recentes');
        const data = await res.json();
        const badge = document.getElementById('notifCount');
        const list  = document.getElementById('notifList');

        if (data.length > 0) {
            badge?.classList.remove('d-none');
            list && (list.innerHTML = data.map(n => `
                <div class="notif-item unread" onclick="marcarLida(${n.id})">
                    <div class="notif-item-icon"><i class="${n.iconeCss}"></i></div>
                    <div class="notif-body">
                        <div class="notif-title">${n.titulo}</div>
                        <div class="notif-msg">${n.mensagem}</div>
                    </div>
                </div>`).join(''));
        } else {
            badge?.classList.add('d-none');
        }
    } catch {}
}

async function marcarLida(id) {
    await fetch(`/Notificacoes/Marcar/${id}`, { method: 'POST', headers: { 'RequestVerificationToken': getToken() } });
}

async function marcarTodasLidas() {
    await fetch('/Notificacoes/MarcarTodas', { method: 'POST', headers: { 'RequestVerificationToken': getToken() } });
    document.getElementById('notifCount')?.classList.add('d-none');
    document.getElementById('notifList').innerHTML = `
        <div class="notif-empty">
            <i class="bi bi-bell-slash fs-3 text-muted d-block mb-2"></i>
            <span class="text-muted small">Sem notificações</span>
        </div>`;
}

function getToken() {
    return document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
}

if (document.getElementById('notifBtn')) {
    carregarNotificacoes();
    setInterval(carregarNotificacoes, 60000);
}

// ── FINANCEIRO: MARCAR PAGO ────────────────────
document.querySelectorAll('[data-pago-toggle]').forEach(btn => {
    btn.addEventListener('click', async () => {
        const id  = btn.dataset.pagoToggle;
        const res = await fetch(`/Financeiro/MarcarPago/${id}`, {
            method: 'POST', headers: { 'RequestVerificationToken': getToken() }
        });
        if (res.ok) {
            const data = await res.json();
            btn.className = `btn btn-sm ${data.pago ? 'btn-success' : 'btn-outline-secondary'}`;
            btn.style.minWidth = '100px';
            btn.style.fontSize = '12px';
            btn.innerHTML = data.pago
                ? '<i class="bi bi-check-circle-fill me-1"></i>Pago'
                : '<i class="bi bi-circle me-1"></i>Pendente';
        }
    });
});
