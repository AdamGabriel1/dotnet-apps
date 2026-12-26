import { h, $, api as rawApi, request as rawRequest, qs, act, toast, modal, formModal, confirmModal, router, live, badge, empty, table, when, date, num, copy, download } from './base.js';

// O token vive só nesta aba (sessionStorage) e some ao fechá-la ou sair.
const KEY = 'sv.token', ENVS = ['dev', 'staging', 'prod'];
let me; // {label, environment, permissions}
const auth = o => ({ ...o, headers: { 'X-Vault-Token': sessionStorage.getItem(KEY) || '' } });
const guard = p => p.catch(e => { if (e.status === 401 && me) logout('Sua sessão expirou ou o token foi revogado.'); throw e; });
const api = (path, o) => guard(rawApi(path, auth(o)));
const request = (path, o) => guard(rawRequest(path, auth(o)));
const enc = encodeURIComponent;
const secretPath = (p, e, k) => `/api/v1/projects/${enc(p)}/envs/${enc(e)}/secrets` + (k ? '/' + enc(k) : '');

function logout(msg) {
  sessionStorage.removeItem(KEY);
  if (msg) sessionStorage.setItem('sv.msg', msg);
  location.reload(); // descarta da memória qualquer valor já revelado
}

function login() {
  const err = h('div', { class: 'note bad', role: 'alert', hidden: true }), go = h('button', { class: 'go' }, 'Entrar');
  const msg = sessionStorage.getItem('sv.msg');
  sessionStorage.removeItem('sv.msg');
  const form = h('form', { class: 'stack', onsubmit: async e => {
    e.preventDefault();
    err.hidden = true;
    go.disabled = true;
    sessionStorage.setItem(KEY, form.elements.token.value.trim());
    try { me = await api('/api/v1/tokens/self'); form.reset(); start(); }
    catch (x) {
      sessionStorage.removeItem(KEY);
      err.textContent = x.status === 401 ? 'Token inválido, expirado ou revogado.' : x.message;
      err.hidden = false;
      go.disabled = false;
    }
  } }, h('label', {}, 'Token de acesso', h('input', { name: 'token', type: 'password', class: 'mono', required: true, autocomplete: 'off' })), err, h('div', {}, go));
  $('main').replaceChildren(h('div', { class: 'login' }, h('h2', {}, 'Entrar no cofre'), msg && h('div', { class: 'note' }, msg), form,
    h('p', { class: 'hint' }, 'O token fica só nesta aba do navegador e é apagado quando você sai ou a fecha.')));
  form.elements.token.focus();
}

function start() {
  const admin = me.permissions.admin, nav = $('.top nav');
  nav.replaceChildren(h('a', { href: '#/segredos' }, 'Segredos'), ...(admin ? [h('a', { href: '#/tokens' }, 'Tokens'), h('a', { href: '#/auditoria' }, 'Auditoria'), h('a', { href: '#/chave' }, 'Chave mestra')] : []));
  $('#side').replaceChildren(h('span', {}, me.label), h('button', { onclick: () => logout() }, 'Sair'));
  router(admin ? { segredos: secretsView, tokens: tokensView, auditoria: auditView, chave: keyView } : { segredos: secretsView }, 'segredos');
}

// ---- segredos
function secretsView(page, ctx) {
  const box = h('div', {});
  page.append(box);
  const newProject = () => formModal('Novo projeto', [
    h('label', {}, 'Nome', h('input', { name: 'name', class: 'mono', required: true, pattern: '[a-z][a-z0-9\\-]{1,62}', title: 'Minúsculas, números e hífen, começando por letra' }), h('small', {}, 'Minúsculas, números e hífen, começando por letra.')),
    h('label', {}, 'Descrição', h('input', { name: 'description', maxlength: 500 })),
  ], 'Criar projeto', async f => {
    const p = await api('/api/v1/projects', { method: 'POST', json: { name: f.get('name'), description: f.get('description') } });
    toast('Projeto criado com os ambientes dev, staging e prod.');
    location.hash = '#/segredos/' + p.name;
  });
  live(ctx, box, signal => api('/api/v1/projects', { signal }), projects => {
    const add = me.permissions.admin && h('button', { onclick: newProject }, 'Novo projeto');
    if (!projects.length) return [h('div', { class: 'head' }, h('h2', {}, 'Segredos'), add), empty('Nenhum projeto.', me.permissions.admin ? 'Crie um projeto para guardar os primeiros segredos.' : 'Este token não dá acesso a nenhum projeto.')];
    const project = projects.find(p => p.name === ctx.args[0]) || projects[0];
    const envs = ENVS.filter(e => project.environments.some(x => x.name === e) && (!me.environment || me.environment === e));
    const env = envs.includes(ctx.args[1]) ? ctx.args[1] : envs[0];
    const list = h('div', {});
    environment(ctx, list, project.name, env);
    return [
      h('div', { class: 'head' }, h('h2', { class: 'break' }, project.name),
        projects.length > 1 && h('select', { 'aria-label': 'Projeto', style: { width: 'auto' }, value: project.name, onchange: e => { location.hash = `#/segredos/${e.target.value}/${env}`; } }, projects.map(p => h('option', {}, p.name))), add),
      project.description && h('p', { class: 'dim' }, project.description),
      h('nav', { class: 'envs', 'aria-label': 'Ambiente' }, envs.map(e => h('a', { href: `#/segredos/${project.name}/${e}`, class: e, 'aria-current': e === env && 'page' }, e))),
      list,
    ];
  });
}

function environment(ctx, box, project, env) {
  const can = me.permissions;
  const edit = key => formModal(key ? 'Nova versão de ' + key : 'Novo segredo', [
    h('p', { class: 'dim' }, `${project} / ${env}`),
    !key && h('label', {}, 'Chave', h('input', { name: 'key', class: 'mono', required: true, pattern: '[A-Za-z_][A-Za-z0-9_.\\-]{0,255}', title: 'Letras, números, _ . e -, sem começar por número', placeholder: 'DATABASE_URL', autocomplete: 'off', spellcheck: 'false' })),
    h('label', {}, 'Valor', h('textarea', { name: 'value', class: 'mono', rows: 5, autocomplete: 'off', spellcheck: 'false' }), h('small', {}, 'As versões anteriores continuam no histórico.')),
  ], 'Salvar', async (f, form) => {
    // FormData troca \n por \r\n; o segredo precisa ser gravado como digitado.
    const r = await api(secretPath(project, env, key || f.get('key')), { method: 'PUT', json: { value: form.elements.value.value } });
    toast(`${r.key} salvo na versão ${r.version}.`);
    refresh();
  });
  const doExport = f => e => act(e.currentTarget, async () => download(f === 'env' ? `${project}-${env}.env` : `${project}-${env}.json`, await (await request(`/api/v1/projects/${enc(project)}/envs/${env}/export?format=${f}`)).blob()));
  const tools = h('div', { class: 'row', style: { marginBottom: '14px' } }, can.write && h('button', { class: 'go', onclick: () => edit() }, 'Novo segredo'),
    can.readValue && [h('button', { onclick: doExport('env') }, 'Exportar .env'), h('button', { onclick: doExport('json') }, 'Exportar JSON')]);
  const list = h('div', {});
  box.append(tools, list);
  if (!can.readMetadata) { list.append(h('div', { class: 'note' }, 'Este token não pode listar segredos.' + (can.write ? ' Ele pode gravar.' : ''))); return; }
  const refresh = live(ctx, list, signal => api(secretPath(project, env), { signal }), items => items.length
    ? table([['Chave'], ['Valor'], ['Versão', 'num'], ['Alterado em'], ['']], items.map(s => [
      h('button', { class: 'link mono', title: 'Ver histórico', onclick: e => act(e.currentTarget, () => versions(project, env, s.key)) }, s.key),
      can.readValue ? secretValue(ctx, project, env, s.key) : h('span', { class: 'dim' }, 'Sem permissão de leitura'), s.currentVersion, when(s.updatedAtUtc),
      h('div', { class: 'row' }, can.write && [h('button', { onclick: () => edit(s.key) }, 'Alterar'), h('button', { class: 'del', onclick: () =>
        confirmModal('Revogar ' + s.key + '?', `Aplicações que leem este segredo em ${project}/${env} passam a receber erro 404. O histórico é mantido e salvar um novo valor reativa a chave.`, 'Revogar', async () => {
          await api(secretPath(project, env, s.key), { method: 'DELETE' });
          toast(`${s.key} revogado.`);
          refresh();
        }) }, 'Revogar')])]))
    : empty(`Nenhum segredo em ${env}.`, can.write ? 'Use “Novo segredo” para gravar o primeiro.' : ''));
}

// Mostra o valor sob demanda e o esconde de novo após 30 s. Cada leitura é auditada pelo servidor.
function secretValue(ctx, project, env, key, version) {
  const get = async () => (await api(secretPath(project, env, key) + (version ? '?version=' + version : ''), { signal: ctx.signal })).value;
  const out = h('span', { class: 'mono break val' }, '••••••••');
  let timer;
  const hide = () => { clearTimeout(timer); out.textContent = '••••••••'; show.textContent = 'Mostrar'; };
  const show = h('button', { class: 'link', 'aria-label': 'Mostrar ou ocultar ' + key, onclick: () => {
    if (show.textContent === 'Ocultar') return hide();
    act(show, async () => { out.textContent = await get() || '(vazio)'; show.textContent = 'Ocultar'; timer = setTimeout(hide, 30000); });
  } }, 'Mostrar');
  return h('div', { class: 'secret' }, out, show, h('button', { class: 'link', 'aria-label': 'Copiar ' + key, onclick: e => act(e.currentTarget, async () => copy(await get())) }, 'Copiar'));
}

async function versions(project, env, key) {
  const list = await api(secretPath(project, env, key) + '/versions'), ctl = new AbortController();
  modal('Histórico de ' + key, table([['Versão', 'num'], ['Estado'], ['Criada em'], ['Por'], ...(me.permissions.readValue ? [['Valor']] : [])], list.map(v => [
    v.version, v.isActive ? badge('Ativa', 'ok') : badge('Revogada', ''), when(v.createdAtUtc), h('span', { class: 'break' }, v.createdBy),
    ...(me.permissions.readValue ? [secretValue({ signal: ctl.signal }, project, env, key, v.version)] : [])])), { wide: true }).addEventListener('close', () => ctl.abort());
}

// ---- tokens
const PERMS = [['readMetadata', 'Listar chaves'], ['readValue', 'Ler valores'], ['write', 'Gravar e revogar'], ['admin', 'Administrar tudo']];
function tokenState(t) {
  if (t.revokedAtUtc) return ['Revogado', ''];
  if (t.expiresAtUtc && date(t.expiresAtUtc) <= new Date()) return ['Expirado', 'warn'];
  return ['Ativo', 'ok'];
}
function tokensView(page, ctx) {
  const box = h('div', {});
  page.append(h('div', { class: 'head' }, h('h2', {}, 'Tokens de acesso'), h('button', { class: 'go', onclick: e => act(e.currentTarget, create) }, 'Novo token')), box);
  const refresh = live(ctx, box, signal => api('/api/v1/tokens', { signal }), list => list.length ? table([['Nome'], ['Estado'], ['Alcance'], ['Permissões'], ['Expira em'], ['Criado em'], ['']], list.map(t => {
    const [label, kind] = tokenState(t), p = t.permissions;
    return [h('span', { class: 'break' }, t.name), badge(label, kind), p.admin ? 'Todos os projetos' : `${t.project || 'nenhum projeto'} / ${t.environment || 'todos os ambientes'}`,
      p.admin ? 'Administrador' : PERMS.filter(([k]) => p[k]).map(([, l]) => l).join(', '), t.expiresAtUtc ? when(t.expiresAtUtc) : 'Nunca', when(t.createdAtUtc),
      t.isRoot ? h('span', { class: 'dim' }, 'Definido no servidor') : label === 'Ativo' && h('button', { class: 'del', onclick: () => confirmModal(`Revogar ${t.name}?`, 'Quem usa este token perde o acesso imediatamente. Não dá para desfazer.', 'Revogar', async () => {
        await api('/api/v1/tokens/' + t.id, { method: 'DELETE' });
        toast('Token revogado.');
        refresh();
      }) }, 'Revogar')];
  })) : empty('Nenhum token.', ''));

  async function create() {
    const projects = await api('/api/v1/projects');
    const scope = h('div', { class: 'stack2' },
      h('label', {}, 'Projeto', h('select', { name: 'project' }, projects.map(p => h('option', {}, p.name)))),
      h('label', {}, 'Ambiente', h('select', { name: 'environment' }, h('option', { value: '' }, 'Todos'), ENVS.map(e => h('option', {}, e)))));
    const sync = e => { const on = e.target.form.elements.admin.checked; scope.hidden = on; for (const k of ['readMetadata', 'readValue', 'write']) e.target.form.elements[k].disabled = on; };
    formModal('Novo token', [
      h('label', {}, 'Nome', h('input', { name: 'name', maxlength: 128, required: true, placeholder: 'deploy-producao' })), scope,
      h('fieldset', {}, h('legend', {}, 'Permissões'), PERMS.map(([k, l]) => h('label', { class: 'check' }, h('input', { type: 'checkbox', name: k, checked: k === 'readMetadata' || k === 'readValue', onchange: k === 'admin' ? sync : null }), l))),
      h('label', {}, 'Expira em', h('input', { name: 'exp', type: 'datetime-local' }), h('small', {}, 'Vazio não expira.')),
    ], 'Criar token', async f => {
      const admin = f.has('admin');
      if (!admin && !f.get('project')) throw new Error('Crie um projeto antes, ou marque “Administrar tudo”.');
      const t = await api('/api/v1/tokens', { method: 'POST', json: { name: f.get('name'), project: admin ? null : f.get('project'), environment: admin ? null : f.get('environment') || null,
        readMetadata: f.has('readMetadata'), readValue: f.has('readValue'), write: f.has('write'), admin, expiresAtUtc: f.get('exp') ? new Date(f.get('exp')).toISOString() : null } });
      refresh();
      modal('Copie o token agora', [h('div', { class: 'note warn' }, 'Ele não será mostrado de novo. Se perder, revogue e crie outro.'), h('pre', {}, t.token), h('div', { class: 'row', style: { marginTop: '12px' } }, h('button', { class: 'go', onclick: () => copy(t.token) }, 'Copiar token'))]);
    });
  }
}

// ---- auditoria
const EVENTS = { SECRET_READ: ['Leitura', 'info'], SECRET_WRITE: ['Gravação', 'ok'], SECRET_DELETE: ['Revogação de segredo', 'warn'], TOKEN_CREATED: ['Token criado', 'ok'], TOKEN_REVOKED: ['Token revogado', 'warn'], KEY_ROTATED: ['Chave rotacionada', 'warn'], ACCESS_DENIED: ['Acesso negado', 'bad'], PROJECT_CREATED: ['Projeto criado', 'ok'] };
function auditView(page, ctx) {
  let n = 1, f = {};
  const box = h('div', {});
  const form = h('form', { class: 'bar', onsubmit: e => { e.preventDefault(); n = 1; f = Object.fromEntries(new FormData(form)); refresh(); } },
    h('label', {}, 'Projeto', h('input', { name: 'project' })), h('label', {}, 'Ambiente', h('select', { name: 'environment' }, h('option', { value: '' }, 'Todos'), ENVS.map(e => h('option', {}, e)))),
    h('label', {}, 'Chave', h('input', { name: 'secretKey', class: 'mono' })), h('label', {}, 'De', h('input', { name: 'from', type: 'datetime-local' })), h('label', {}, 'Até', h('input', { name: 'to', type: 'datetime-local' })),
    h('button', { class: 'go' }, 'Filtrar'), h('button', { type: 'button', onclick: () => { form.reset(); f = {}; n = 1; refresh(); } }, 'Limpar'));
  page.append(h('div', { class: 'head' }, h('h2', {}, 'Auditoria')), form, box);
  const go = p => { n = p; refresh(); }, iso = v => v && new Date(v).toISOString();
  const refresh = live(ctx, box, signal => api('/api/v1/audit?' + qs({ ...f, from: iso(f.from), to: iso(f.to), actor: f.actor, page: n, pageSize: 50 }), { signal }), r => r.items.length ? [
    h('p', { class: 'dim' }, r.total === 1 ? '1 evento' : `${num(r.total)} eventos`, f.actor && [' deste token. ', h('button', { class: 'link', onclick: () => { delete f.actor; go(1); } }, 'Ver todos')]),
    table([['Quando'], ['Evento'], ['Quem'], ['Onde'], ['IP'], ['Detalhe']], r.items.map(a => [when(a.occurredAtUtc), badge(...(EVENTS[a.event] || [a.event, ''])),
      a.actorId && a.actorId !== 'anonymous' ? h('button', { class: 'link', title: 'Ver só este token', onclick: () => { f.actor = a.actorId; go(1); } }, a.actorLabel || a.actorId) : 'Anônimo',
      h('span', { class: 'mono break' }, [a.project, a.environment, a.secretKey].filter(Boolean).join(' / ') || '–'), h('span', { class: 'mono' }, a.sourceIp || '–'), h('span', { class: 'break' }, a.detail || '–')])),
    r.totalPages > 1 && h('div', { class: 'row', style: { marginTop: '16px' } }, h('button', { disabled: n <= 1, onclick: () => go(n - 1) }, 'Anterior'), h('span', { class: 'dim' }, `Página ${r.page} de ${r.totalPages}`), h('button', { disabled: n >= r.totalPages, onclick: () => go(n + 1) }, 'Próxima')),
  ] : empty('Nenhum evento.', 'Ajuste ou limpe os filtros.'));
}

// ---- rotação da chave mestra
function keyView(page) {
  const key = h('input', { name: 'key', class: 'mono', required: true, autocomplete: 'off', spellcheck: 'false' });
  const go = h('button', { class: 'go' }, 'Rotacionar chave');
  const form = h('form', { class: 'stack narrow', onsubmit: e => {
    e.preventDefault();
    confirmModal('Rotacionar a chave mestra agora?', 'Se a nova chave se perder, ninguém consegue mais abrir os segredos.', 'Rotacionar', async () => {
      const r = await api('/api/v1/admin/rotate-master-key', { method: 'POST', json: { newMasterKeyBase64: key.value.trim() } });
      form.reset();
      form.replaceWith(h('div', { class: 'note' }, `Pronto: ${num(r.dataKeysRotated)} chaves de dados foram cifradas de novo. Troque agora SECRETVAULT_MASTER_KEY no servidor pela nova chave. Sem isso, os segredos não abrem depois do próximo reinício.`));
    });
  } },
    h('label', {}, 'Nova chave mestra (32 bytes em Base64)', key),
    h('div', { class: 'row' }, h('button', { type: 'button', onclick: () => { key.value = btoa(String.fromCharCode(...crypto.getRandomValues(new Uint8Array(32)))); } }, 'Gerar chave'), h('button', { type: 'button', onclick: () => key.value && copy(key.value) }, 'Copiar')),
    h('label', { class: 'check' }, h('input', { type: 'checkbox', required: true }), 'Já guardei a nova chave em um lugar seguro'), h('div', {}, go));
  page.append(h('div', { class: 'head' }, h('h2', {}, 'Chave mestra')),
    h('p', {}, 'A rotação cifra de novo só as chaves de dados de cada ambiente. Os segredos não mudam e continuam disponíveis.'),
    h('p', {}, 'Guarde a nova chave antes de continuar. Depois da rotação, atualize SECRETVAULT_MASTER_KEY no servidor: a chave antiga deixa de funcionar no próximo reinício.'), form);
}

if (sessionStorage.getItem(KEY)) {
  api('/api/v1/tokens/self').then(x => { me = x; start(); }, e => {
    if (e.status === 401) { sessionStorage.removeItem(KEY); login(); }
    else $('main').replaceChildren(h('div', { class: 'note bad', role: 'alert' }, e.message), h('button', { onclick: () => location.reload() }, 'Tentar de novo'));
  });
} else login();
