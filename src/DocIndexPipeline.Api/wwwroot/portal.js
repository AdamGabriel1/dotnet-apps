import { h, $, api, request, qs, act, toast, modal, formModal, badge, empty, table, when, num, download } from './base.js';

const P = '/api/portal';
export const TIPOS = { ata: ['Ata', 'info'], lei: ['Lei', 'ok'], decreto: ['Decreto', 'warn'], portaria: ['Portaria', 'info'], memorando: ['Memorando', ''], outro: ['Outro', ''] };
const ACOES = { ingestao: 'Documento recebido', versao: 'Nova versão', duplicata: 'Envio repetido', falha: 'Falha', metadados: 'Classificação alterada', nota: 'Nota no vault' };
const tipoBadge = t => badge((TIPOS[t]?.[0] || t).toUpperCase(), TIPOS[t]?.[1]);
const title = d => d.numero ? `${TIPOS[d.tipo]?.[0] || d.tipo} ${d.numero}${d.ano ? '/' + d.ano : ''}` : d.fileName;
const day = s => s ? s.split('-').reverse().join('/') : '–';
const tipoOptions = all => [all && h('option', { value: '' }, all), Object.entries(TIPOS).map(([v, [l]]) => h('option', { value: v }, l))];

// Campos de classificação, usados no envio e na edição.
export const metaFields = (d = {}, all) => [
  h('label', {}, 'Tipo', h('select', { name: 'tipo', value: d.tipo || '' }, tipoOptions(all))),
  h('label', {}, 'Número', h('input', { name: 'numero', value: d.numero || '', placeholder: '014/2019' })),
  h('label', {}, 'Ano', h('input', { name: 'ano', value: d.ano || '', inputmode: 'numeric', pattern: '[0-9]{4}', title: 'Quatro dígitos' })),
  h('label', {}, 'Data do documento', h('input', { name: 'data_documento', type: 'date', value: d.data || '' })),
  h('label', {}, 'Origem ou setor', h('input', { name: 'origem', value: d.origem || '', maxlength: 120 })),
];

export function portalView({ snippet, diffView, pager, status }) {
  const openText = async (d, versao) => {
    const text = await api(`${P}/documents/${d.documentId}/text?` + qs({ versao }));
    const MAX = 300000;
    modal(`${title(d)}, versão ${versao}`, [text.length > MAX && h('div', { class: 'note warn' }, 'Texto longo: mostrando o começo.'),
      text.trim() ? h('div', { class: 'texto', tabindex: 0 }, text.slice(0, MAX)) : empty('Nenhum texto extraído.', 'O arquivo pode ser uma digitalização sem OCR.')], { wide: true });
  };
  const openDiff = async d => {
    const vs = (d.versoes || (await api(`${P}/documents/${d.documentId}`)).versoes).filter(v => v.status === 'Indexed');
    if (vs.length < 2) return toast('Este documento só tem uma versão indexada.');
    const out = h('div', { 'aria-live': 'polite' });
    const pick = (label, i) => h('label', {}, label, h('select', { value: vs[i].versionId, onchange: () => act(null, run) }, vs.map(v => h('option', { value: v.versionId }, `Versão ${v.versao}, ${when(v.criadaEm)}`))));
    const from = pick('De', 1), to = pick('Para', 0);
    const run = async () => out.replaceChildren(...diffView(await api('/api/v1/documents/diff?' + qs({ fromVersionId: $('select', from).value, toVersionId: $('select', to).value }))));
    modal('Mudanças em ' + title(d), [h('div', { class: 'bar' }, from, to), out], { wide: true });
    await run();
  };
  const openNote = async path => modal(path, h('div', { class: 'texto', tabindex: 0 }, await api(`${P}/notes?` + qs({ path }))), { wide: true });
  const makeNote = async d => {
    const r = await api(`${P}/documents/${d.documentId}/export-mdforge`, { method: 'POST' });
    toast(`Nota ${r.criada ? 'criada' : 'atualizada'}: ${r.path}`);
    return r;
  };
  const backlinksBox = async d => {
    const r = await api(`${P}/documents/${d.documentId}/backlinks`);
    if (r.status !== 'ok') return h('div', { class: 'note' + (r.status === 'indisponivel' ? ' warn' : '') }, r.mensagem);
    if (!r.items.length) return h('p', { class: 'dim' }, 'Nenhuma nota cita este documento. Para citar, use ', h('span', { class: 'mono' }, `[[${r.nota.replace(/^.*\//, '').replace(/\.md$/, '')}]]`), '.');
    return table([['Nota'], ['Linha', 'num'], ['Trecho']], r.items.map(b => [
      h('button', { class: 'link', onclick: e => act(e.currentTarget, () => openNote(b.source)) }, b.title), b.line, h('span', { class: 'break' }, b.context)]));
  };
  const openBacklinks = async d => modal('Quem cita ' + title(d), await backlinksBox(d), { wide: true });
  const button = (label, fn) => h('button', { onclick: e => act(e.currentTarget, fn) }, label);

  const openDetails = async (id, changed) => {
    const d = await api(`${P}/documents/${id}`);
    const [links, audit] = await Promise.all([backlinksBox(d), api(`${P}/audit?` + qs({ documentId: id }))]);
    const reopen = () => { box.close(); changed?.(); return openDetails(id, changed); };
    const edit = () => formModal('Classificar documento', [metaFields(d), h('label', {}, 'Tags', h('input', { name: 'tags', value: d.tags || '' }))], 'Salvar', async f => {
      const v = Object.fromEntries(f);
      await api(`${P}/documents/${id}/metadata`, { method: 'PUT', json: { ...v, dataDocumento: v.data_documento } });
      toast('Classificação salva.');
      await reopen();
    });
    const box = modal(title(d), [
      h('div', { class: 'row' }, tipoBadge(d.tipo), button('Classificar', async () => edit()), button(d.nota ? 'Atualizar nota no vault' : 'Gerar nota no vault', async () => { await makeNote(d); await reopen(); }),
        d.nota && button('Abrir nota', () => openNote(d.nota)), h('a', { class: 'btn', href: '#/enviar/' + encodeURIComponent(d.externalKey), onclick: () => box.close() }, 'Enviar nova versão')),
      h('dl', {}, [['Arquivo', d.fileName], ['Número', d.numero || '–'], ['Ano', d.ano || '–'], ['Data', day(d.data)], ['Origem', d.origem || '–'], ['Tags', d.tags || '–'], ['Nota', d.nota || '–']]
        .map(([k, v]) => [h('dt', {}, k), h('dd', { class: 'break' }, v)])),
      h('h3', {}, 'Versões'), d.versoes.filter(v => v.status === 'Indexed').length > 1 && button('Ver diff', () => openDiff(d)),
      table([['Versão', 'num'], ['Status'], ['Recebida em'], ['Hash'], ['']], d.versoes.map(v => [v.versao, status(v.status), when(v.criadaEm),
        h('span', { class: 'mono', title: v.hash }, v.hash.slice(0, 12)), v.status === 'Indexed' ? button('Ver texto', () => openText(d, v.versao)) : h('span', { class: 'break' }, v.erro || '')])),
      h('h3', {}, 'Notas que citam'), links,
      h('details', {}, h('summary', {}, 'Auditoria'), table([['Quando'], ['Evento'], ['Detalhe']], audit.map(a => [when(a.criadoEm), ACOES[a.acao] || a.acao, h('span', { class: 'break' }, a.detalhe)]))),
    ], { wide: true });
  };

  return (page, ctx) => {
    let n = 1, seq = 0;
    const out = h('div', { 'aria-live': 'polite' });
    const query = () => Object.fromEntries(new FormData(form));
    const run = () => act(form.querySelector('.go'), async () => {
      const mine = ++seq, q = query();
      const r = await api(`${P}/search?` + qs({ ...q, page: n }), { signal: ctx.signal });
      if (mine === seq) draw(r, q);
    });
    const exportBtn = (q, format, label) => button('Exportar ' + label, async () => download('portal.' + format, await (await request(`${P}/export?` + qs({ ...q, format }))).blob()));
    const card = d => h('article', {},
      h('div', { class: 'row' }, tipoBadge(d.tipo), h('button', { class: 'link name break', onclick: e => act(e.currentTarget, () => openDetails(d.documentId, run)) }, title(d)), h('span', { class: 'dim' }, `Versão ${d.versao}`)),
      h('div', { class: 'dim break' }, [title(d) !== d.fileName && d.fileName, d.data && day(d.data), d.origem, d.tags].filter(Boolean).join(' · ')),
      h('p', { class: 'break' }, snippet(d.snippet || '')),
      h('div', { class: 'row acoes' }, button('Ver texto', () => openText(d, d.versao)), d.versao > 1 && button('Ver diff', () => openDiff(d)),
        button(d.nota ? 'Atualizar nota no vault' : 'Gerar nota no vault', async () => { await makeNote(d); run(); }), button('Ver backlinks', () => openBacklinks(d))));
    const draw = (r, q) => {
      const filtered = Object.values(q).some(Boolean);
      out.replaceChildren(...[
        h('div', { class: 'head' }, h('h3', {}, 'Documentos ', h('span', { class: 'dim' }, `(${num(r.total)})`)), r.total > 0 && [exportBtn(q, 'csv', 'CSV'), exportBtn(q, 'ndjson', 'NDJSON')]),
        ...(r.items.length ? r.items.map(card) : [filtered ? empty('Nenhum documento encontrado.', 'Tente menos palavras ou retire os filtros.') : empty('Nenhum documento indexado ainda.', h('a', { href: '#/enviar' }, 'Envie a primeira ata, lei ou memorando.'))]),
        pager(r.page, r.pageSize, r.total, p => { n = p; run(); scrollTo(0, 0); }),
        q.q && n === 1 && h('h3', {}, 'Notas do vault ', r.notas.status === 'ok' && h('span', { class: 'dim' }, `(${r.notas.items.length})`)),
        q.q && n === 1 && (r.notas.status !== 'ok' ? h('div', { class: 'note' + (r.notas.status === 'indisponivel' ? ' warn' : '') }, r.notas.mensagem)
          : r.notas.items.length ? r.notas.items.map(x => h('article', {},
            h('button', { class: 'link name break', onclick: e => act(e.currentTarget, () => openNote(x.path)) }, x.path),
            h('p', { class: 'break' }, snippet(x.snippet)),
            x.documentId && h('div', { class: 'row acoes' }, button('Ver documento', () => openDetails(x.documentId, run)))))
          : h('p', { class: 'dim' }, 'Nenhuma nota encontrada.')),
      ].flat().filter(Boolean));
    };
    const form = h('form', { class: 'bar', role: 'search', onsubmit: e => { e.preventDefault(); n = 1; run(); } },
      h('label', { class: 'wide' }, 'Texto', h('input', { name: 'q', type: 'search', maxlength: 512, placeholder: 'Palavras ou número, como 014/2019' })),
      h('label', {}, 'Tipo', h('select', { name: 'tipo', onchange: () => { n = 1; run(); } }, tipoOptions('Todos'))),
      h('label', {}, 'Ano', h('input', { name: 'ano', inputmode: 'numeric', pattern: '[0-9]{4}', title: 'Quatro dígitos', size: 5 })),
      h('label', {}, 'Setor', h('input', { name: 'setor' })), h('label', {}, 'Tag', h('input', { name: 'tag' })), h('button', { class: 'go' }, 'Buscar'));
    page.append(h('div', { class: 'head' }, h('h2', {}, 'Portal de atas, leis e memorandos'), h('a', { class: 'btn', href: '#/enviar' }, 'Enviar documentos')), form, out);
    run();
    if (ctx.args[0]) act(null, () => openDetails(ctx.args[0], run)); // link direto: #/portal/<id>
  };
}
