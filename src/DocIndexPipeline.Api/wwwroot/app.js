import { h, api, request, qs, act, toast, router, live, badge, empty, table, when, num, bytes, download } from './base.js';
import { portalView, metaFields } from './portal.js';

const STATUS = { Pending: ['Na fila', 'info'], Processing: ['Processando', 'warn'], Indexed: ['Indexado', 'ok'], Failed: ['Falhou', 'bad'], Duplicate: ['Duplicado', ''] };
const st = s => badge(...(STATUS[s] || [s, '']));
const busy = s => s === 'Pending' || s === 'Processing';
const PAGE = 20, D = '/api/v1/documents';
const docLink = (id, name) => h('a', { class: 'break', href: '#/documento/' + id }, name);

const exportBtns = (q = '') => [['csv', 'CSV'], ['ndjson', 'NDJSON']].map(([f, l]) => h('button', { onclick: e => act(e.currentTarget, async () =>
  download('documents.' + f, await (await request(`${D}/export?` + qs({ format: f, q }))).blob())) }, 'Exportar ' + l));

const pager = (page, size, total, go) => total > size && h('div', { class: 'row', style: { marginTop: '16px' } },
  h('button', { disabled: page <= 1, onclick: () => go(page - 1) }, 'Anterior'),
  h('span', { class: 'dim' }, `Página ${page} de ${Math.ceil(total / size)}`),
  h('button', { disabled: page * size >= total, onclick: () => go(page + 1) }, 'Próxima'));

const retry = (btn, id, done) => act(btn, async () => { await api(`${D}/${id}/retry`, { method: 'POST' }); toast('Reprocessamento na fila.'); done(); });

function documentsView(page, ctx) {
  let n = 1, status = '';
  const box = h('div', {});
  page.append(h('div', { class: 'head' }, h('h2', {}, 'Documentos'),
    h('select', { 'aria-label': 'Filtrar por status', style: { width: 'auto' }, onchange: e => { status = e.target.value; n = 1; refresh(); } },
      h('option', { value: '' }, 'Todos os status'), ['Indexed', 'Pending', 'Processing', 'Failed'].map(s => h('option', { value: s }, STATUS[s][0]))),
    exportBtns(), h('a', { class: 'btn', href: '#/enviar' }, 'Enviar documentos')), box);
  const refresh = live(ctx, box, signal => api(`${D}?` + qs({ status, page: n, pageSize: PAGE }), { signal }), r => !r.total
    ? empty(status ? 'Nenhum documento com esse status.' : 'Nenhum documento ainda.', status ? '' : h('a', { href: '#/enviar' }, 'Envie o primeiro PDF, DOCX ou CSV.'))
    : [h('p', { class: 'dim' }, r.total === 1 ? '1 documento' : `${num(r.total)} documentos`),
      table([['Arquivo'], ['Chave externa'], ['Status'], ['Versão', 'num'], ['Tags'], ['Alterado em'], ['']], r.items.map(d => [
        docLink(d.documentId, d.fileName), h('span', { class: 'mono break' }, d.externalKey), st(d.status), d.version, d.tags || '–', when(d.updatedAt),
        d.status === 'Failed' && h('button', { onclick: e => retry(e.currentTarget, d.documentId, refresh) }, 'Tentar de novo')])),
      pager(r.page, r.pageSize, r.total, p => { n = p; refresh(); })], 3000);
}

function documentView(page, ctx) {
  const id = ctx.args[0], box = h('div', {}), diff = h('div', {});
  page.append(box, diff);
  const refresh = live(ctx, box, signal => api(`${D}/${id}`, { signal }), d => {
    const ready = d.versions.filter(v => v.status === 'Indexed');
    const pick = (name, i) => h('select', { name, value: ready[i]?.versionId }, ready.map(v => h('option', { value: v.versionId }, 'Versão ' + v.version)));
    return [
      h('div', { class: 'head' }, h('h2', { class: 'break' }, d.fileName), d.status === 'Failed' && h('button', { onclick: e => retry(e.currentTarget, id, refresh) }, 'Tentar de novo'),
        h('a', { class: 'btn', href: '#/enviar/' + encodeURIComponent(d.externalKey) }, 'Enviar nova versão')),
      h('dl', {}, h('dt', {}, 'Status'), h('dd', {}, st(d.status)), h('dt', {}, 'Tipo'), h('dd', {}, d.fileType.toUpperCase()), h('dt', {}, 'Chave externa'), h('dd', { class: 'mono' }, d.externalKey),
        h('dt', {}, 'Tags'), h('dd', {}, d.tags || '–'), h('dt', {}, 'ID'), h('dd', { class: 'mono' }, d.documentId)),
      h('h3', {}, 'Versões'),
      table([['Versão', 'num'], ['Status'], ['Páginas', 'num'], ['Criada em'], ['Erro']], d.versions.map(v => [v.version, st(v.status), v.pageCount ?? '–', when(v.createdAt), h('span', { class: 'break' }, v.error || '–')])),
      ready.length > 1 && [h('h3', {}, 'Comparar versões'), h('form', { class: 'bar', onsubmit: e => {
        e.preventDefault();
        const f = new FormData(e.target);
        act(e.submitter, async () => diff.replaceChildren(...diffView(await api(`${D}/diff?` + qs({ fromVersionId: f.get('from'), toVersionId: f.get('to') }), { signal: ctx.signal }))));
      } }, h('label', {}, 'De', pick('from', 1)), h('label', {}, 'Para', pick('to', 0)), h('button', { class: 'go' }, 'Comparar'))],
    ].flat().filter(Boolean);
  }, 3000);
}
function diffView(d) {
  if (!d.added && !d.removed) return [h('p', {}, 'As duas versões têm o mesmo texto.')];
  // Trechos longos sem mudança são recolhidos, mantendo 3 linhas de contexto.
  const keep = new Set();
  d.lines.forEach((l, i) => { if (l.type !== ' ') for (let k = i - 3; k <= i + 3; k++) keep.add(k); });
  const out = [];
  let skipped = 0;
  const flush = () => { if (skipped) out.push(h('div', { class: 'gap' }, skipped === 1 ? '1 linha igual' : `${num(skipped)} linhas iguais`)); skipped = 0; };
  d.lines.forEach((l, i) => {
    if (!keep.has(i)) { skipped++; return; }
    flush();
    out.push(h('div', { class: l.type === '+' ? 'add' : l.type === '-' ? 'rem' : '' }, `${l.type} ${l.text}`));
  });
  flush();
  const MAX = 5000;
  return [h('p', {}, `Linhas adicionadas: ${num(d.added)}. Removidas: ${num(d.removed)}.`),
    out.length > MAX && h('div', { class: 'note warn' }, `Mostrando as primeiras ${num(MAX)} linhas do resultado.`), h('div', { class: 'diff mono' }, out.slice(0, MAX))].filter(Boolean);
}

function uploadView(page, ctx) {
  let files = [];
  const key = ctx.args[0] || '', list = h('div', {}), out = h('div', { 'aria-live': 'polite' });
  const go = h('button', { class: 'go', disabled: true }, 'Enviar');
  const keyInput = h('input', { name: 'externalKey', class: 'mono', value: key });
  const input = h('input', { type: 'file', multiple: true, accept: '.pdf,.docx,.csv', class: 'file', onchange: () => { add(input.files); input.value = ''; } });
  const add = fs => { files.push(...fs); draw(); };
  const draw = () => {
    go.disabled = !files.length;
    keyInput.disabled = files.length > 1;
    list.replaceChildren(...files.map((f, i) => h('div', { class: 'row picked' }, h('span', { class: 'break' }, f.name), h('span', { class: 'dim' }, bytes(f.size)),
      h('button', { type: 'button', class: 'link', 'aria-label': 'Tirar ' + f.name, onclick: () => { files.splice(i, 1); draw(); } }, 'Tirar'))));
  };
  const drop = h('label', { class: 'drop' }, h('b', {}, 'Arraste arquivos ou clique para escolher'), h('span', { class: 'dim' }, 'PDF, DOCX ou CSV'), input);
  for (const ev of ['dragenter', 'dragover']) drop.addEventListener(ev, e => { e.preventDefault(); drop.classList.add('over'); });
  for (const ev of ['dragleave', 'drop']) drop.addEventListener(ev, e => { e.preventDefault(); drop.classList.remove('over'); });
  drop.addEventListener('drop', e => add(e.dataTransfer.files));

  let batch;
  const show = r => {
    batch?.abort(); // para de acompanhar o lote anterior
    batch = new AbortController();
    ctx.signal.addEventListener('abort', () => batch.abort(), { once: true });
    const box = h('div', {});
    out.replaceChildren(h('h3', {}, 'Resultado do envio'), box);
    // Consulta cada documento: a resposta do lote omite os duplicados.
    const stop = batch, wait = async signal => {
      const rows = await Promise.all(r.documents.map(async x => busy(x.status) && !stop.signal.aborted
        ? { ...x, ...await api(`${D}/${x.documentId}`, { signal }).then(d => { const v = d.versions.find(v => v.versionId === x.versionId); return { name: d.fileName, status: v?.status || x.status, error: v?.error }; }) }
        : { ...x, name: x.name || await api(`${D}/${x.documentId}`, { signal }).then(d => d.fileName) }));
      r.documents = rows;
      return rows;
    };
    live({ signal: batch.signal }, box, wait, rows => table([['Documento'], ['Versão', 'num'], ['Status'], ['Detalhe']], rows.map(x => [
      docLink(x.documentId, x.name), x.version || '–', st(x.status), h('span', { class: 'break' }, x.error || (x.status === 'Duplicate' ? 'Conteúdo idêntico já existia; nada foi reprocessado.' : '–'))])), 1200);
  };
  const form = h('form', { class: 'stack narrow', onsubmit: e => {
    e.preventDefault();
    const fd = new FormData(form);
    for (const f of files) fd.append('files', f);
    act(go, async () => { show(await api(`${D}/ingest`, { method: 'POST', body: fd })); files = []; draw(); }).then(() => { go.disabled = !files.length; });
  } }, drop, list,
    h('label', {}, 'Chave externa', keyInput, h('small', {}, 'Opcional, só para um arquivo. Repetir a chave cria uma nova versão do mesmo documento. Sem ela, vale o nome do arquivo.')),
    h('div', { class: 'meta' }, metaFields({}, 'Pelo nome do arquivo')),
    h('label', {}, 'Tags', h('input', { name: 'tags', placeholder: 'contratos,juridico' })), h('div', {}, go));
  const dgo = h('button', {}, 'Importar pasta');
  const dir = h('form', { class: 'stack narrow', onsubmit: e => {
    e.preventDefault();
    const f = new FormData(dir);
    act(dgo, async () => show(await api(`${D}/ingest`, { method: 'POST', json: { directoryPath: f.get('dir'), pattern: f.get('pattern'), tags: f.get('tags') || null } })));
  } }, h('label', {}, 'Pasta no servidor', h('input', { name: 'dir', class: 'mono', required: true, placeholder: '/app/data/incoming' }), h('small', {}, 'Precisa estar dentro do diretório autorizado na configuração.')),
    h('label', {}, 'Padrão', h('input', { name: 'pattern', class: 'mono', value: '*' })), h('label', {}, 'Tags', h('input', { name: 'tags' })), h('div', {}, dgo));
  page.append(h('div', { class: 'head' }, h('h2', {}, key ? 'Enviar nova versão' : 'Enviar documentos')), form, h('details', {}, h('summary', {}, 'Importar uma pasta do servidor'), dir), out);
}

// O trecho vem com <mark> no meio de texto não escapado: separa pelas marcas e usa só nós de texto.
const snippet = s => s.split(/<mark>(.*?)<\/mark>/s).map((t, i) => i % 2 ? h('mark', {}, t) : t);

function searchView(page, ctx) {
  let n = 1, query;
  const out = h('div', { 'aria-live': 'polite' });
  const form = h('form', { class: 'bar', role: 'search', onsubmit: e => { e.preventDefault(); n = 1; query = Object.fromEntries(new FormData(form)); run(); } },
    h('label', { class: 'wide' }, 'Texto', h('input', { name: 'q', type: 'search', required: true, maxlength: 512 })),
    h('label', {}, 'Tipo', h('select', { name: 'fileType' }, h('option', { value: '' }, 'Todos'), ['pdf', 'docx', 'csv'].map(t => h('option', { value: t }, t.toUpperCase())))),
    h('label', {}, 'Tag', h('input', { name: 'tag' })),
    h('label', {}, 'De', h('input', { name: 'from', type: 'date' })), h('label', {}, 'Até', h('input', { name: 'to', type: 'date' })), h('button', { class: 'go' }, 'Buscar'));
  // O banco guarda "AAAA-MM-DD HH:MM:SS" em UTC; o dia escolhido é o dia local.
  const utc = (day, time) => day && new Date(`${day}T${time}`).toISOString().slice(0, 19).replace('T', ' ');
  const run = () => act(form.querySelector('.go'), async () => {
    const r = await api('/api/v1/search?' + qs({ ...query, from: utc(query.from, '00:00:00'), to: utc(query.to, '23:59:59'), page: n, pageSize: PAGE }), { signal: ctx.signal });
    out.replaceChildren(...(r.items.length ? [
      h('div', { class: 'head' }, h('span', { class: 'dim', style: { flex: '1' } }, r.total === 1 ? '1 resultado' : `${num(r.total)} resultados`), exportBtns(query.q)),
      ...r.items.map(x => h('article', {}, h('a', { class: 'name break', href: '#/documento/' + x.documentId }, x.fileName),
        h('div', { class: 'dim' }, `${x.fileType.toUpperCase()}, versão ${x.version}, ${when(x.createdAt)}, chave `, h('span', { class: 'mono' }, x.externalKey)), h('p', { class: 'break' }, snippet(x.snippet)))),
      pager(r.page, r.pageSize, r.total, p => { n = p; run(); scrollTo(0, 0); })].filter(Boolean) : [empty('Nada encontrado.', 'Tente menos palavras ou retire os filtros.')]));
  });
  page.append(h('div', { class: 'head' }, h('h2', {}, 'Buscar no conteúdo')), form, out);
  form.elements.q.focus();
}

router({ portal: portalView({ snippet, diffView, pager, status: st }), documentos: documentsView, documento: documentView, enviar: uploadView, buscar: searchView }, 'portal');
