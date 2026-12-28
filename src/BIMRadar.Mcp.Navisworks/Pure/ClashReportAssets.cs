namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// Body, style and script of the report page. No double quote in the text (they are C# verbatim strings), no
    /// address of any kind, and nothing puts markup from data into the page.
    /// </summary>
    public static partial class ClashReportPage
    {
        private const string Body = @"<body>
<header>
<div><h1 id='title'></h1><p id='created' class='muted'></p></div>
<button id='theme' type='button' class='btn'>Dark</button>
</header>
<main>
<div id='notes'></div>
<section id='dash' aria-label='Dashboard'>
<div id='tiles'></div>
<p id='scope' class='muted'></p>
<div id='cards'></div>
</section>
<section id='list' aria-label='Clashes'>
<div id='filters'>
<input id='search' type='search' placeholder='Search names, ids, comments'>
<select id='f_o' aria-label='Open or closed'></select>
<select id='f_s' aria-label='Status'></select>
<select id='f_p' aria-label='Priority'></select>
<select id='f_a' aria-label='Assigned to'></select>
<select id='f_t' aria-label='Test'></select>
<select id='f_dc' aria-label='Discipline'></select>
<select id='f_lv' aria-label='Level'></select>
<select id='f_ch' aria-label='Changes'></select>
<select id='f_by' aria-label='Last comment by'></select>
<button id='pair' type='button' class='btn on' hidden></button>
<span class='switch'><button id='grouped' type='button' class='btn'>Grouped by test</button><button id='flat' type='button' class='btn'>One list</button></span>
<button id='fold' type='button' class='btn'>Collapse all</button>
<button id='clear' type='button' class='btn'>Clear</button>
<span id='count' role='status'></span>
</div>
<table><thead><tr id='head'></tr></thead><tbody id='rows'></tbody></table>
<p id='empty' class='muted' hidden>No clash fits these filters.</p>
<div id='pager'><button id='prev' type='button' class='btn'>Previous</button><span id='page'></span><button id='next' type='button' class='btn'>Next</button></div>
</section>
</main>
<div id='viewer' role='dialog' aria-modal='true' aria-label='Picture of the clash' hidden>
<button id='v_prev' type='button' class='arrow' aria-label='Previous picture'>&#8249;</button>
<figure><img id='v_img' alt=''><figcaption id='v_text'></figcaption></figure>
<button id='v_next' type='button' class='arrow' aria-label='Next picture'>&#8250;</button>
<button id='v_close' type='button' class='arrow' aria-label='Close'>&#10005;</button>
</div>
<div id='tip' role='status' hidden></div>
<svg id='ns' width='0' height='0' aria-hidden='true'></svg>
<noscript><p>This report needs JavaScript. Open it in Edge or Chrome.</p></noscript>
";

        private const string Light = "--page:#f5f6f8;--card:#ffffff;--ink:#191c21;--muted:#5f6772;--line:#e3e6ea;--axis:#c3c8cf;--accent:#257de0;--wash:#eaf2fc;--s0:#ec4647;--s1:#f2a600;--s2:#257de0;--s3:#008a17;--s4:#6a4ce2;--note:#fff5d6;--noteline:#e5c465;--head1:#d3e6ff;--head2:#ffdada;color-scheme:light;";
        private const string Dark = "--page:#101215;--card:#191c21;--ink:#eceef1;--muted:#9aa2ad;--line:#2b3037;--axis:#474e58;--accent:#338ced;--wash:#1d2a3b;--s0:#dc3c3d;--s1:#d28e05;--s2:#338ced;--s3:#0aac23;--s4:#9887ef;--note:#332b12;--noteline:#6b5a1f;--head1:#1c3452;--head2:#4a2529;color-scheme:dark;";

        private const string Style = ":root{" + Light + "}"
            + "@media screen and (prefers-color-scheme:dark){:root:not([data-theme=light]){" + Dark + "}}"
            + "@media screen{:root[data-theme=dark]{" + Dark + "}}" + Rules;

        private const string Rules = @"
*{box-sizing:border-box}
[hidden]{display:none!important}
body{font-family:'Segoe UI',system-ui,-apple-system,sans-serif;font-size:13px;line-height:1.4;color:var(--ink);background:var(--page);margin:0}
header{display:flex;justify-content:space-between;align-items:flex-start;gap:16px;padding:20px 24px 4px}
h1{font-size:22px;font-weight:600;margin:0}
h2{font-size:13px;font-weight:600;margin:0 0 10px}
.muted{color:var(--muted);margin:2px 0 0}
main{padding:8px 24px 32px}
.note{background:var(--note);border:1px solid var(--noteline);border-radius:8px;padding:8px 12px;margin:0 0 8px}
.btn{font:inherit;color:var(--ink);background:var(--card);border:1px solid var(--line);border-radius:7px;padding:5px 12px;cursor:pointer}
.btn:hover{border-color:var(--accent)}
.btn.on{background:var(--wash);border-color:var(--accent)}
.btn:disabled{opacity:.45;cursor:default;border-color:var(--line)}
button:focus-visible,select:focus-visible,input:focus-visible,[tabindex]:focus-visible{outline:2px solid var(--accent);outline-offset:1px}
#tiles{display:grid;grid-template-columns:repeat(5,minmax(0,1fr));gap:12px;margin:4px 0 0}
.tile{font:inherit;text-align:left;color:var(--ink);background:var(--card);border:1px solid var(--line);border-radius:10px;padding:12px 16px;cursor:pointer}
.tile:disabled{cursor:default}
.tile.on{border-color:var(--accent);background:var(--wash)}
.tile .label{color:var(--muted)}
.tile .value{font-size:30px;font-weight:600;line-height:1.2}
.tile .sub{color:var(--muted);font-size:11px;min-height:15px}
#scope{margin:6px 0 10px;font-size:12px}
#cards{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:12px;align-items:stretch;grid-auto-flow:dense}
.card{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:14px 16px;min-width:0}
.card.two{grid-column:span 2}
.card.all{grid-column:1/-1}
.card svg{display:block;width:100%;height:auto;overflow:visible;font-size:12px}
.card svg text{fill:var(--ink)}
.card svg text.soft{fill:var(--muted);font-size:11px}
.card svg .hit{fill:transparent}
.card svg [role=button]{cursor:pointer}
.card svg [role=button]:hover .hit{fill:var(--wash)}
.card svg .on .hit{fill:var(--wash);stroke:var(--accent)}
.card svg .grid{stroke:var(--line);stroke-width:1}
.card svg .base{stroke:var(--axis);stroke-width:1}
.legend{display:flex;flex-wrap:wrap;gap:6px 8px;margin-top:12px}
.legend .btn{padding:2px 9px;display:flex;align-items:center;gap:6px}
.dot{display:inline-block;width:9px;height:9px;border-radius:50%;background:var(--axis);flex:none;-webkit-print-color-adjust:exact;print-color-adjust:exact}
#list{margin-top:18px}
#filters{position:sticky;top:0;z-index:3;display:flex;flex-wrap:wrap;gap:8px;align-items:center;background:var(--page);padding:10px 0}
#filters select,#search{font:inherit;color:var(--ink);background:var(--card);border:1px solid var(--line);border-radius:7px;padding:5px 8px;max-width:170px}
#search{width:220px;max-width:220px}
#count{margin-left:auto;font-weight:600}
table{width:100%;border-collapse:separate;border-spacing:0;background:var(--card);border:1px solid var(--line);border-radius:10px}
th,td{text-align:left;vertical-align:top;padding:8px 8px;border-bottom:1px solid var(--line);overflow-wrap:anywhere}
th{position:sticky;top:var(--bar,52px);z-index:2;background:var(--card);color:var(--muted);font-weight:600;font-size:12px;cursor:pointer;user-select:none;white-space:nowrap;overflow-wrap:normal}
tbody tr.row:hover td{background:var(--wash)}
tbody tr:last-child td{border-bottom:0}
td.shot{width:112px}
.thumb{display:block;padding:0;border:1px solid var(--line);border-radius:6px;background:none;cursor:zoom-in;line-height:0;overflow:hidden}
.thumb img{width:104px;height:65px;object-fit:cover}
.name{font-weight:600}
.small{color:var(--muted);font-size:11px}
.more{display:block;font:inherit;font-size:11px;color:var(--accent);background:none;border:0;padding:0;margin-top:4px;cursor:pointer}
.badge{display:inline-block;font-size:11px;font-weight:600;border:1px solid var(--accent);border-radius:999px;padding:0 7px;margin-left:6px;white-space:nowrap}
.pill{display:inline-flex;align-items:center;gap:6px;border:1px solid var(--line);border-radius:999px;padding:1px 9px 1px 7px;white-space:nowrap}
.mark{display:flex;align-items:center;gap:6px;white-space:nowrap}
.mark .dot{border-radius:3px}
.id{font:inherit;font-size:11px;color:var(--accent);background:var(--card);border:1px solid var(--line);border-radius:5px;padding:0 6px;cursor:pointer;margin-top:2px;white-space:nowrap}
td.act{max-width:230px;min-width:100px}
td.act .text{max-height:2.8em;overflow:hidden;white-space:pre-wrap}
td.date{white-space:nowrap}
.switch{display:inline-flex}
.switch .btn{border-radius:0}
.switch .btn:first-child{border-radius:7px 0 0 7px}
.switch .btn:last-child{border-radius:0 7px 7px 0;border-left:0}
th.i1{background:var(--head1);color:var(--ink)}
th.i2{background:var(--head2);color:var(--ink)}
th .key{display:block;font-weight:400;font-size:11px}
th .key .dot{width:8px;height:8px;border-radius:2px;margin-right:4px}
.gone{font-style:italic;color:var(--muted)}
tr.test td{background:var(--page);border-top:2px solid var(--axis);padding:10px 8px}
.test-head{display:flex;flex-wrap:wrap;gap:6px 22px;align-items:center}
.test-name{font:inherit;font-size:14px;font-weight:600;color:var(--ink);background:none;border:0;padding:0;cursor:pointer;text-align:left}
.stat{display:flex;flex-direction:column;font-size:11px;color:var(--muted);min-width:44px}
.stat b{font-size:13px;font-weight:600;color:var(--ink);display:flex;align-items:center;gap:5px}
tr.details td{background:var(--page);padding:12px 20px}
.facts{display:grid;grid-template-columns:max-content minmax(0,1fr);gap:2px 16px;margin-bottom:10px}
.facts span:nth-child(odd){color:var(--muted)}
.comment{margin:0 0 8px;white-space:pre-wrap}
#pager{display:flex;gap:10px;align-items:center;margin-top:12px}
#tip{position:fixed;right:16px;bottom:16px;z-index:6;background:var(--ink);color:var(--card);border-radius:7px;padding:6px 12px}
#viewer{position:fixed;inset:0;z-index:5;display:flex;align-items:center;justify-content:center;gap:12px;background:rgba(8,10,12,.88);padding:24px}
#viewer figure{margin:0;max-width:min(1100px,calc(100vw - 160px));text-align:center}
#viewer img{width:100%;min-width:min(960px,calc(100vw - 160px));max-height:calc(100vh - 140px);object-fit:contain;border-radius:8px}
#viewer figcaption{color:#fff;margin-top:10px;white-space:pre-line;overflow-wrap:anywhere}
.arrow{font-size:26px;line-height:1;width:44px;height:44px;flex:none;color:#fff;background:rgba(255,255,255,.12);border:0;border-radius:50%;cursor:pointer}
.arrow:disabled{opacity:.25;cursor:default}
#v_close{position:absolute;top:16px;right:16px;font-size:18px}
@media screen and (max-width:1280px){
header{padding:14px 16px 2px}
main{padding:8px 16px 24px}
#cards{grid-template-columns:repeat(2,minmax(0,1fr))}
th,td{padding:6px 5px}
.test-head{gap:4px 14px}
td.shot{width:92px}
.thumb img{width:84px;height:53px}
}
@media screen and (max-width:1000px){
body{font-size:12px}
#tiles{gap:8px}
.tile{padding:8px 10px}
.tile .value{font-size:24px}
td.act{min-width:80px;max-width:140px}
.wide-only{display:none}
th{font-size:11px;white-space:normal}
}
@media print{
@page{size:A4 landscape;margin:8mm}
body{background:#fff;font-size:9px}
header{padding:0}
main{padding:4px 0}
#theme,#filters select,#filters .btn,#search,#pager,#tip,.more,#viewer,.legend .btn:not(.shown){display:none!important}
#dash{break-inside:avoid;zoom:.62}
#tiles{grid-template-columns:repeat(5,minmax(0,1fr))}
#cards{grid-template-columns:repeat(3,minmax(0,1fr))}
.card,.tile{break-inside:avoid}
#list{break-before:page;margin:0}
#filters{position:static;background:#fff;padding:0 0 4px}
#count{margin:0}
th{position:static;white-space:normal}
th.i1,th.i2,.stat .dot{-webkit-print-color-adjust:exact;print-color-adjust:exact}
tr.test{break-after:avoid}
tr.test td{padding:6px 4px}
.test-name{font-size:11px;color:var(--ink)}
.stat b{font-size:9px}
.stat{font-size:8px}
thead{display:table-header-group}
tr{break-inside:avoid}
th,td{padding:3px 4px}
.small,.id,.badge{font-size:8px}
.id{border:0;padding:0;color:var(--ink)}
td.shot{width:82px}
.thumb{border-radius:3px}
.thumb img{width:76px;height:48px}
}
";

        private const string Script = @"
'use strict';
(function () {
var data = JSON.parse(document.getElementById('data').textContent);
var pictures = JSON.parse(document.getElementById('pics').textContent);
var PAGE = 100;
var NONE = '\u0001none';
var TOP = 10;
var rows = data.rows;
var priorityAt = new Map(), priorityColor = new Map();
data.priorities.forEach(function (p, i) { priorityAt.set(p.n, i); if (p.c && /^#[0-9a-fA-F]{6}$/.test(p.c)) { priorityColor.set(p.n, p.c); } });
var statusAt = new Map();
data.statuses.forEach(function (s, i) { statusAt.set(s, i); });
var changeNames = { 'new': 'New since last report', 'solved': 'Solved since last report', 'reopened': 'Reopened' };
var changeShort = { 'new': 'New', 'solved': 'Solved', 'reopened': 'Reopened' };

function $(id) { return document.getElementById(id); }
function el(tag, text, cls) {
  var e = document.createElement(tag);
  if (text !== undefined && text !== null) { e.textContent = text; }
  if (cls) { e.className = cls; }
  return e;
}
var SVG = $('ns').namespaceURI;
function svg(tag, attrs, text) {
  var e = document.createElementNS(SVG, tag);
  Object.keys(attrs || {}).forEach(function (k) { e.setAttribute(k, attrs[k]); });
  if (text !== undefined) { e.textContent = text; }
  return e;
}
function num(n) { return n.toLocaleString('en-US'); }
function last(r) { return r.cm.length ? r.cm[r.cm.length - 1] : null; }
function isOpen(r) { return r.s !== 'Approved' && r.s !== 'Resolved'; }
function statusColor(s) { return statusAt.has(s) ? 'var(--s' + statusAt.get(s) + ')' : 'var(--axis)'; }
function picture(r) {
  var p = typeof r.pi === 'number' ? pictures[r.pi] : null;
  return typeof p === 'string' && /^\/9j\/[A-Za-z0-9+\/]*={0,2}$/.test(p) ? 'data:image/jpeg;base64,' + p : null;
}
rows.forEach(function (r, i) {
  r.i = i;
  var parts = [r.t, r.n, r.g, r.s, r.p, r.a, r.d1, r.d2, r.i1, r.e1, r.u1, r.k1, r.i2, r.e2, r.u2, r.k2, r.lv, r.gr];
  r.cm.forEach(function (c) { parts.push(c.a, c.b); });
  r.text = parts.filter(Boolean).join('\n').toLowerCase();
});

var filters = [
  { id: 'f_o', all: 'Open and closed', get: function (r) { return [isOpen(r) ? 'Open' : 'Closed']; } },
  { id: 'f_s', all: 'Status: all', get: function (r) { return [r.s]; } },
  { id: 'f_p', all: 'Priority: all', get: function (r) { return [r.p]; }, none: '(no priority)' },
  { id: 'f_a', all: 'Assigned: all', get: function (r) { return [r.a]; }, none: '(nobody)' },
  { id: 'f_t', all: 'Test: all', get: function (r) { return [r.t]; } },
  { id: 'f_dc', all: 'Discipline: all', get: function (r) { return [r.d1, r.d2]; }, none: '(not set)' },
  { id: 'f_lv', all: 'Level: all', get: function (r) { return [r.lv]; }, none: '(no level)' },
  { id: 'f_ch', all: 'Changes: all', get: function (r) { return [r.ch]; }, none: '(no change)', label: function (v) { return changeNames[v] || v; } },
  { id: 'f_by', all: 'Last comment: all', get: function (r) { var c = last(r); return [c ? c.a : '']; }, none: '(no comment or author)' }
];
var pair = null;
var names = new Intl.Collator('en', { numeric: true, sensitivity: 'base' });

function choices() {
  filters.forEach(function (f) {
    var seen = new Set();
    rows.forEach(function (r) { f.get(r).forEach(function (v) { seen.add(v ? v : NONE); }); });
    var list = Array.from(seen);
    list.sort(function (a, b) {
      if (a === NONE || b === NONE) { return a === NONE ? 1 : -1; }
      var at = f.id === 'f_s' ? statusAt : f.id === 'f_p' ? priorityAt : null;
      if (at && at.has(a) && at.has(b)) { return at.get(a) - at.get(b); }
      return names.compare(a, b);
    });
    var select = $(f.id);
    var all = el('option', f.all);
    all.value = '';
    select.appendChild(all);
    list.forEach(function (v) {
      var o = el('option', v === NONE ? f.none : f.label ? f.label(v) : v);
      o.value = v;
      select.appendChild(o);
    });
    select.hidden = list.length === 0 || (list.length === 1 && list[0] === NONE);
  });
}

function pairKey(r) {
  var a = r.d1 || NONE, b = r.d2 || NONE;
  return names.compare(a, b) <= 0 ? a + '\u0002' + b : b + '\u0002' + a;
}

// The rows that fit every filter but one: a chart keeps showing all choices of its own filter.
function fitting(skip) {
  var words = $('search').value.toLowerCase().trim();
  var picked = filters.filter(function (f) { return f.id !== skip && $(f.id).value !== ''; });
  return rows.filter(function (r) {
    if (words && r.text.indexOf(words) < 0) { return false; }
    if (pair !== null && skip !== 'pair' && pairKey(r) !== pair) { return false; }
    return picked.every(function (f) { var v = $(f.id).value; return f.get(r).some(function (x) { return (x ? x : NONE) === v; }); });
  });
}

function toggle(id, value) {
  var s = $(id);
  s.value = s.value === value ? '' : value;
  apply();
}

// ---- tiles

function tiles() {
  var box = $('tiles');
  box.textContent = '';
  var total = data.totals ? data.totals.total : rows.length;
  var open = data.totals ? data.totals.open : rows.filter(isOpen).length;
  var ch = data.changes, since = ch && ch.since;
  function listed(id, value) { return rows.some(function (r) { return filters.filter(function (f) { return f.id === id; })[0].get(r).indexOf(value) >= 0; }); }
  function tile(label, value, sub, id, filter) {
    var b = el('button', null, 'tile');
    b.type = 'button';
    b.appendChild(el('div', label, 'label'));
    b.appendChild(el('div', value, 'value'));
    b.appendChild(el('div', sub, 'sub'));
    if (id === 'all') { b.addEventListener('click', clear); }
    else if (id && listed(id, filter)) {
      if ($(id).value === filter) { b.classList.add('on'); }
      b.addEventListener('click', function () { toggle(id, filter); });
    } else { b.disabled = true; }
    box.appendChild(b);
  }
  tile('Clashes', num(total), data.totals ? num(data.totals.tests) + (data.totals.tests === 1 ? ' test' : ' tests') : '', 'all');
  tile('Open', num(open), total ? Math.round(100 * open / total) + '% of all' : '', 'f_o', 'Open');
  tile('Closed', num(total - open), 'Approved or resolved', 'f_o', 'Closed');
  function hidden(n, key) { return n && !listed('f_ch', key) ? 'not listed below' : ''; }
  var more = [ch && ch.reopened ? num(ch.reopened) + ' reopened' : '', ch ? hidden(ch['new'], 'new') : ''].filter(Boolean).join(', ');
  tile('New since last report', since ? num(ch['new']) : '\u2013', since ? more : 'nothing to compare yet', 'f_ch', 'new');
  more = [ch && ch.gone ? num(ch.gone) + ' no longer in the tests' : '', ch ? hidden(ch.solved, 'solved') : ''].filter(Boolean).join(', ');
  tile('Solved since last report', since ? num(ch.solved) : '\u2013', since ? more : 'nothing to compare yet', 'f_ch', 'solved');
}

// ---- charts

function card(title, span) {
  var c = el('div', null, span ? 'card ' + span : 'card');
  c.appendChild(el('h2', title));
  $('cards').appendChild(c);
  return c;
}
function inner(c) { return Math.max(240, c.clientWidth - 32); }

// A bar with a rounded end at the value and a square one at the baseline.
function bar(x, y, w, h, fill) {
  var r = Math.min(4, w);
  var p = svg('path', { d: 'M' + x + ' ' + y + 'h' + (w - r) + 'q' + r + ' 0 ' + r + ' ' + r + 'v' + (h - 2 * r) + 'q0 ' + r + ' ' + (-r) + ' ' + r + 'h' + (r - w) + 'z' });
  p.style.fill = fill;
  return p;
}

function button(g, label, on, click) {
  g.setAttribute('role', 'button');
  g.setAttribute('tabindex', '0');
  g.setAttribute('aria-label', label);
  g.setAttribute('aria-pressed', on ? 'true' : 'false');
  if (on) { g.setAttribute('class', 'on'); }
  g.appendChild(svg('title', {}, label));
  g.addEventListener('click', click);
  g.addEventListener('keydown', function (e) { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); click(); } });
}

function shorten(node, text, width) {
  if (node.getComputedTextLength() <= width) { return; }
  var lo = 0, hi = text.length;
  while (lo < hi) {
    var mid = Math.ceil((lo + hi) / 2);
    node.textContent = text.slice(0, mid) + '\u2026';
    if (node.getComputedTextLength() <= width) { lo = mid; } else { hi = mid - 1; }
  }
  node.textContent = text.slice(0, lo) + '\u2026';
}

function bars(title, items, labelShare, span) {
  var c = card(title, span);
  if (!items.length) { c.appendChild(el('p', 'Nothing to show.', 'muted')); return; }
  var w = inner(c), row = 24, left = Math.round(w * (labelShare || 0.38)), max = 1;
  items.forEach(function (it) { max = Math.max(max, it.value); });
  var s = svg('svg', { viewBox: '0 0 ' + w + ' ' + items.length * row, role: 'group', 'aria-label': title });
  c.appendChild(s);
  items.forEach(function (it, i) {
    var y = i * row, g = svg('g', {});
    s.appendChild(g);
    g.appendChild(svg('rect', { x: 0, y: y + 1, width: w, height: row - 2, rx: 4, 'class': 'hit' }));
    var t = svg('text', { x: 4, y: y + 16 }, it.label);
    g.appendChild(t);
    shorten(t, it.label, left - 14);
    var length = Math.max(it.value ? 2 : 0, (w - left - 46) * it.value / max);
    if (length) { g.appendChild(bar(left, y + 5, length, row - 10, it.color || 'var(--accent)')); }
    g.appendChild(svg('text', { x: left + length + 6, y: y + 16 }, num(it.value)));
    if (it.click) { button(g, it.label + ': ' + num(it.value), it.on, it.click); }
    else { g.appendChild(svg('title', {}, it.label + ': ' + num(it.value))); }
  });
  s.appendChild(svg('line', { x1: left, x2: left, y1: 0, y2: items.length * row, 'class': 'base' }));
}

function counts(list, get) {
  var m = new Map();
  list.forEach(function (r) { var v = get(r) || NONE; m.set(v, (m.get(v) || 0) + 1); });
  return m;
}

// The largest first; what does not fit becomes one line that cannot be clicked.
function top(m, id, none) {
  var all = Array.from(m.entries()).sort(function (a, b) { return b[1] - a[1] || names.compare(a[0], b[0]); });
  var shown = all.length > TOP ? all.slice(0, TOP - 1) : all;
  var items = shown.map(function (e) {
    return { label: e[0] === NONE ? none : e[0], value: e[1], on: $(id).value === e[0], click: function () { toggle(id, e[0]); } };
  });
  if (all.length > shown.length) {
    var rest = 0;
    all.slice(shown.length).forEach(function (e) { rest += e[1]; });
    items.push({ label: (all.length - shown.length) + ' others', value: rest, color: 'var(--axis)' });
  }
  return items;
}

function statusCard() {
  var c = card('By status', rows.some(function (r) { return r.p; }) ? '' : 'two'), m = counts(fitting('f_s'), function (r) { return r.s; }), total = 0;
  var list = data.statuses.filter(function (s) { return m.has(s); });
  m.forEach(function (v, k) { total += v; if (list.indexOf(k) < 0) { list.push(k); } });
  if (!total) { c.appendChild(el('p', 'Nothing to show.', 'muted')); return; }
  var w = inner(c), s = svg('svg', { viewBox: '0 0 ' + w + ' 30', role: 'group', 'aria-label': 'By status' }), x = 0;
  var room = w - 2 * (list.length - 1);
  list.forEach(function (name) {
    var width = Math.max(3, room * m.get(name) / total), g = svg('g', {});
    var rect = svg('rect', { x: x, y: 2, width: Math.max(0, Math.min(width, w - x)), height: 26, rx: 4 });
    rect.style.fill = statusColor(name);
    g.appendChild(rect);
    button(g, name + ': ' + num(m.get(name)), $('f_s').value === name, function () { toggle('f_s', name); });
    s.appendChild(g);
    x += width + 2;
  });
  c.appendChild(s);
  var legend = el('div', null, 'legend');
  list.forEach(function (name) {
    var b = el('button', null, 'btn shown');
    b.type = 'button';
    if ($('f_s').value === name) { b.classList.add('on'); }
    var dot = el('span', null, 'dot');
    dot.style.background = statusColor(name);
    b.appendChild(dot);
    b.appendChild(el('span', name + ' ' + num(m.get(name))));
    b.addEventListener('click', function () { toggle('f_s', name); });
    legend.appendChild(b);
  });
  c.appendChild(legend);
}

function priorityCard() {
  if (!rows.some(function (r) { return r.p; })) { return; }
  var m = counts(fitting('f_p'), function (r) { return r.p; });
  var order = data.priorities.map(function (p) { return p.n; }).filter(function (n) { return m.has(n); });
  Array.from(m.keys()).forEach(function (k) { if (order.indexOf(k) < 0) { order.push(k); } });
  bars('By priority', order.map(function (v) {
    return { label: v === NONE ? '(no priority)' : v, value: m.get(v), color: priorityColor.get(v) || 'var(--axis)', on: $('f_p').value === v, click: function () { toggle('f_p', v); } };
  }));
}

function trendCard() {
  var points = data.changes ? data.changes.trend : [];
  var c = card('Open clashes over time', rows.some(function (r) { return r.d1 || r.d2; }) ? 'two' : 'all');
  if (points.length < 2) {
    c.appendChild(el('p', 'A trend shows from the second day with a report or a test run.', 'muted'));
    return;
  }
  var w = inner(c), h = 170, left = 44, right = 46, bottom = 20;
  var times = points.map(function (p) { return Date.parse(p[0]); });
  var max = 1;
  points.forEach(function (p) { max = Math.max(max, p[1]); });
  var unit = Math.pow(10, Math.floor(Math.log(max) / Math.LN10));
  var step = [0.25, 0.5, 1, 2, 2.5, 5].map(function (k) { return k * unit; }).filter(function (s) { return s * 4 >= max && s >= 1; })[0] || Math.max(1, Math.ceil(max / 4));
  var peak = step * Math.ceil(max / step);
  function x(i) { return left + (w - left - right) * (times[i] - times[0]) / Math.max(1, times[times.length - 1] - times[0]); }
  function y(v) { return 8 + (h - bottom - 8) * (1 - v / peak); }
  var s = svg('svg', { viewBox: '0 0 ' + w + ' ' + h, role: 'img', 'aria-label': 'Open clashes on ' + points.map(function (p) { return p[0] + ': ' + p[1]; }).join(', ') });
  for (var v = 0; v <= peak; v += step) {
    s.appendChild(svg('line', { x1: left, x2: w - right, y1: y(v), y2: y(v), 'class': v ? 'grid' : 'base' }));
    s.appendChild(svg('text', { x: left - 8, y: y(v) + 4, 'text-anchor': 'end', 'class': 'soft' }, num(v)));
  }
  var line = points.map(function (p, i) { return (i ? 'L' : 'M') + x(i).toFixed(1) + ' ' + y(p[1]).toFixed(1); }).join('');
  var area = svg('path', { d: line + 'L' + x(points.length - 1) + ' ' + y(0) + 'L' + x(0) + ' ' + y(0) + 'z' });
  area.style.fill = 'var(--accent)';
  area.style.opacity = '.1';
  s.appendChild(area);
  var path = svg('path', { d: line, 'stroke-width': 2, 'stroke-linejoin': 'round', 'stroke-linecap': 'round' });
  path.style.fill = 'none';
  path.style.stroke = 'var(--accent)';
  s.appendChild(path);
  function dot(i) {
    var d = svg('circle', { cx: x(i), cy: y(points[i][1]), r: 4, 'stroke-width': 2 });
    d.style.fill = 'var(--accent)';
    d.style.stroke = 'var(--card)';
    return d;
  }
  if (points.length <= 30) { points.forEach(function (p, i) { s.appendChild(dot(i)); }); } else { s.appendChild(dot(points.length - 1)); }
  s.appendChild(svg('text', { x: x(points.length - 1) + 9, y: y(points[points.length - 1][1]) + 4 }, num(points[points.length - 1][1])));
  s.appendChild(svg('text', { x: left, y: h - 4, 'class': 'soft' }, points[0][0]));
  s.appendChild(svg('text', { x: w - right, y: h - 4, 'text-anchor': 'end', 'class': 'soft' }, points[points.length - 1][0]));
  var cross = svg('line', { y1: 8, y2: y(0), 'class': 'base' });
  var read = svg('text', { y: 8, 'class': 'soft' });
  cross.style.display = 'none';
  s.appendChild(cross);
  s.appendChild(read);
  s.addEventListener('pointermove', function (e) {
    var box = s.getBoundingClientRect(), at = (e.clientX - box.left) * w / box.width, best = 0;
    points.forEach(function (p, i) { if (Math.abs(x(i) - at) < Math.abs(x(best) - at)) { best = i; } });
    cross.setAttribute('x1', x(best));
    cross.setAttribute('x2', x(best));
    cross.style.display = '';
    read.textContent = points[best][0] + ': ' + num(points[best][1]) + ' open, ' + num(points[best][2]) + ' closed';
    var end = x(best) > w / 2;
    read.setAttribute('x', x(best) + (end ? -6 : 6));
    read.setAttribute('text-anchor', end ? 'end' : 'start');
  });
  s.addEventListener('pointerleave', function () { cross.style.display = 'none'; read.textContent = ''; });
  c.appendChild(s);
}

function matrixCard() {
  if (!rows.some(function (r) { return r.d1 || r.d2; })) { return; }
  var list = fitting('pair'), c = card('By discipline pair'), size = new Map(), cells = new Map(), max = 1;
  list.forEach(function (r) {
    var key = pairKey(r), a = r.d1 || NONE, b = r.d2 || NONE;
    cells.set(key, (cells.get(key) || 0) + 1);
    size.set(a, (size.get(a) || 0) + 1);
    if (a !== b) { size.set(b, (size.get(b) || 0) + 1); }
  });
  if (!size.size) { c.appendChild(el('p', 'Nothing to show.', 'muted')); return; }
  var all = Array.from(size.keys()).sort(function (a, b) { return size.get(b) - size.get(a) || names.compare(a, b); });
  var shown = all.slice(0, 8);
  cells.forEach(function (v) { max = Math.max(max, v); });
  var w = inner(c), left = Math.round(w * 0.2), head = 18, cw = (w - left) / shown.length, ch = 30;
  var s = svg('svg', { viewBox: '0 0 ' + w + ' ' + (head + ch * shown.length), role: 'group', 'aria-label': 'By discipline pair' });
  c.appendChild(s);
  function label(v) { return v === NONE ? '(not set)' : v; }
  function words(x, y, text, width, anchor) {
    var t = svg('text', { x: x, y: y, 'class': 'soft', 'text-anchor': anchor || 'start' }, text);
    t.appendChild(svg('title', {}, text));
    s.appendChild(t);
    if (t.getComputedTextLength() > width) {
      var n = text.length;
      while (n > 1 && t.getComputedTextLength() > width) { n--; t.textContent = text.slice(0, n) + '\u2026'; }
    }
  }
  shown.forEach(function (a, i) {
    words(left + cw * i + cw / 2, 12, label(a), cw - 4, 'middle');
    words(0, head + ch * i + 19, label(a), left - 8);
    shown.forEach(function (b, j) {
      if (j > i) { return; }
      var key = names.compare(a, b) <= 0 ? a + '\u0002' + b : b + '\u0002' + a, value = cells.get(key) || 0;
      var g = svg('g', {}), x = left + cw * j + 1, y = head + ch * i + 1;
      var fill = svg('rect', { x: x, y: y, width: cw - 2, height: ch - 2, rx: 4 });
      fill.style.fill = value ? 'var(--accent)' : 'var(--line)';
      fill.style.opacity = value ? (0.12 + 0.88 * value / max).toFixed(2) : '.5';
      g.appendChild(fill);
      if (value) {
        var t = svg('text', { x: x + cw / 2 - 1, y: y + 18, 'text-anchor': 'middle' }, num(value));
        if (value / max > 0.55) { t.style.fill = '#fff'; }
        g.appendChild(t);
        button(g, label(a) + ' and ' + label(b) + ': ' + num(value), pair === key, function () {
          pair = pair === key ? null : key;
          apply();
        });
        if (pair === key) { fill.setAttribute('stroke-width', 2); fill.style.stroke = 'var(--ink)'; }
      }
      s.appendChild(g);
    });
  });
  if (all.length > shown.length) { c.appendChild(el('p', (all.length - shown.length) + ' smaller disciplines are not in the grid.', 'muted')); }
}

function charts() {
  var at = window.scrollY, box = $('cards');
  box.style.minHeight = box.offsetHeight + 'px';
  box.textContent = '';
  statusCard();
  priorityCard();
  bars('By assigned person', top(counts(fitting('f_a'), function (r) { return r.a; }), 'f_a', '(nobody)'));
  trendCard();
  matrixCard();
  var levels = rows.some(function (r) { return r.lv; });
  bars('Tests with most open clashes', top(counts(fitting('f_t').filter(isOpen), function (r) { return r.t; }), 'f_t', ''), 0.5, levels ? 'two' : 'all');
  if (levels) { bars('By level', top(counts(fitting('f_lv'), function (r) { return r.lv; }), 'f_lv', '(no level)')); }
  box.style.minHeight = '';
  window.scrollTo(window.scrollX, at);
}

// ---- table

var tests = data.tests || [];
var testAt = new Map();
rows.forEach(function (r) {
  if (typeof r.ti === 'number' && tests[r.ti]) { return; }
  if (!testAt.has(r.t)) { testAt.set(r.t, tests.length); tests.push({ n: r.t, c: [] }); }
  r.ti = testAt.get(r.t);
});
var typeNames = { Hard: 'Hard', HardConservative: 'Hard (Conservative)', Clearance: 'Clearance', Duplicate: 'Duplicates' };
var stateNames = { New: 'Not run', Old: 'Old', Partial: 'Partial', Complete: 'OK' };
var grouped = true, folded = new Set();

function place(r) { return [r.gr, r.lv].filter(Boolean).join(' : '); }
var columns = [
  { h: 'Image', cls: 'shot' },
  { h: 'Clash name', key: function (r) { return r.n; } },
  { h: 'Status', key: function (r) { return statusAt.has(r.s) ? statusAt.get(r.s) : data.statuses.length; } },
  { h: 'Priority', key: function (r) { return priorityAt.has(r.p) ? priorityAt.get(r.p) : null; } },
  { h: 'Grid location', key: place },
  { h: 'Date found', key: function (r) { return r.df; }, cls: 'wide-only' },
  { h: 'Assigned', key: function (r) { return r.a; } },
  { h: 'Latest comment', key: function (r) { var c = last(r); return c && c.w ? Date.parse(c.w.replace(' ', 'T')) : null; } },
  { h: 'Item 1', key: function (r) { return r.i1; }, cls: 'i1', mark: '#e0322f', note: 'red in the picture' },
  { h: 'Item 2', key: function (r) { return r.i2; }, cls: 'i2', mark: '#17a53a', note: 'green in the picture' }
];
var sortBy = -1, sortDown = false, shown = rows.slice(), page = 0;
var withPictures = rows.some(picture);
function columnCount() { return columns.length - (withPictures ? 0 : 1); }

function sort() {
  var key = sortBy < 0 ? null : columns[sortBy].key, sign = sortDown ? -1 : 1;
  shown.sort(function (a, b) {
    if (grouped && a.ti !== b.ti) { return a.ti - b.ti; }
    if (!key) { return a.i - b.i; }
    var x = key(a), y = key(b);
    var noX = x === null || x === undefined || x === '', noY = y === null || y === undefined || y === '';
    if (noX || noY) { return noX && noY ? a.i - b.i : noX ? 1 : -1; }
    var d = typeof x === 'number' ? x - y : names.compare(x, y);
    return d === 0 ? a.i - b.i : sign * d;
  });
}

function head() {
  var tr = $('head');
  tr.textContent = '';
  columns.forEach(function (c, i) {
    if (i === 0 && !withPictures) { return; }
    var th = el('th', c.h + (sortBy === i ? (sortDown ? ' \u25BC' : ' \u25B2') : ''), c.cls);
    if (c.note) {
      var key = el('span', null, 'key'), mark = el('span', null, 'dot');
      mark.style.background = c.mark;
      key.appendChild(mark);
      key.appendChild(el('span', c.note));
      th.appendChild(key);
    }
    if (c.key) {
      th.addEventListener('click', function () {
        sortDown = sortBy === i ? !sortDown : false;
        sortBy = i;
        sort();
        page = 0;
        head();
        draw();
      });
    }
    tr.appendChild(th);
  });
}

function tip(text) {
  var t = $('tip');
  t.textContent = text;
  t.hidden = false;
  clearTimeout(tip.timer);
  tip.timer = setTimeout(function () { t.hidden = true; }, 1600);
}

function copy(text) {
  function old() {
    var box = document.createElement('textarea');
    box.value = text;
    document.body.appendChild(box);
    box.select();
    var ok = false;
    try { ok = document.execCommand('copy'); } catch (e) { }
    box.remove();
    tip(ok ? 'Copied ' + text : 'Could not copy. The id is ' + text);
  }
  if (navigator.clipboard && navigator.clipboard.writeText) {
    navigator.clipboard.writeText(text).then(function () { tip('Copied ' + text); }, old);
  } else { old(); }
}

function idButton(id) {
  var b = el('button', 'id ' + id, 'id');
  b.type = 'button';
  b.title = 'Copy the Revit element id';
  b.addEventListener('click', function () { copy(id); });
  return b;
}

function details(r) {
  var tr = el('tr', null, 'details');
  var td = el('td');
  td.colSpan = columnCount();
  var facts = el('div', null, 'facts');
  function line(label, value) {
    if (value === null || value === undefined || value === '') { return; }
    facts.appendChild(el('span', label));
    facts.appendChild(el('span', value));
  }
  line('Test', r.t);
  line('Group', r.g);
  line('Date found', r.df);
  line('Distance (mm)', r.d === null ? null : String(r.d));
  line('Disciplines', [r.d1, r.d2].filter(Boolean).join(' and '));
  if (r.x !== null) { line('Clash point (mm)', 'x ' + r.x + ', y ' + r.y + ', z ' + r.z); }
  line('Item 1 path', r.g1 ? 'Element deleted' : r.k1);
  line('Item 1 UniqueId', r.u1);
  line('Item 2 path', r.g2 ? 'Element deleted' : r.k2);
  line('Item 2 UniqueId', r.u2);
  td.appendChild(facts);
  td.appendChild(el('strong', r.cm.length ? 'Comments' : 'No comments'));
  r.cm.forEach(function (c) {
    var p = el('div', null, 'comment');
    p.appendChild(el('div', [c.a, c.w].filter(Boolean).join(', '), 'small'));
    p.appendChild(el('div', c.b));
    td.appendChild(p);
  });
  tr.appendChild(td);
  return tr;
}

function rowOf(r) {
  var tr = el('tr', null, 'row');
  function cell(cls) { var td = el('td', null, cls); tr.appendChild(td); return td; }
  if (withPictures) {
    var shot = cell('shot'), source = picture(r);
    if (source) {
      var b = el('button', null, 'thumb');
      b.type = 'button';
      b.setAttribute('aria-label', 'Show the picture of ' + r.n);
      var img = el('img');
      img.alt = '';
      img.loading = 'lazy';
      img.src = source;
      b.appendChild(img);
      b.addEventListener('click', function () { view(r, b); });
      shot.appendChild(b);
    }
  }
  var name = cell();
  name.appendChild(el('span', r.n, 'name'));
  if (r.ch) { name.appendChild(el('span', changeShort[r.ch] || r.ch, 'badge')); }
  if (!grouped) { name.appendChild(el('div', r.t, 'small')); }
  var more = el('button', 'Details', 'more');
  more.type = 'button';
  var extra = null;
  more.addEventListener('click', function () {
    if (extra) { extra.remove(); extra = null; more.textContent = 'Details'; return; }
    extra = details(r);
    tr.after(extra);
    more.textContent = 'Hide details';
  });
  name.appendChild(more);
  var pill = el('span', null, 'pill'), dot = el('span', null, 'dot');
  dot.style.background = statusColor(r.s);
  pill.appendChild(dot);
  pill.appendChild(el('span', r.s));
  cell().appendChild(pill);
  var priority = cell();
  if (r.p) {
    var mark = el('span', null, 'mark'), square = el('span', null, 'dot');
    if (priorityColor.has(r.p)) { square.style.background = priorityColor.get(r.p); }
    mark.appendChild(square);
    mark.appendChild(el('span', r.p));
    priority.appendChild(mark);
  }
  cell().textContent = place(r);
  cell('wide-only date').textContent = r.df ? r.df.slice(0, 10) : '';
  cell().textContent = r.a || '';
  var action = cell('act'), note = last(r);
  if (note) {
    action.appendChild(el('div', note.b, 'text'));
    action.appendChild(el('div', [note.a, note.w].filter(Boolean).join(', '), 'small'));
  }
  [[r.i1, r.e1, r.g1], [r.i2, r.e2, r.g2]].forEach(function (item) {
    var td = cell();
    if (item[2]) { td.appendChild(el('div', 'Element deleted', 'gone')); return; }
    if (item[1]) { td.appendChild(idButton(item[1])); }
    td.appendChild(el('div', item[0] || ''));
  });
  return tr;
}

function heading(index, listed, again) {
  var test = tests[index], tr = el('tr', null, 'test'), td = el('td'), box = el('div', null, 'test-head');
  td.colSpan = columnCount();
  var closed = folded.has(index);
  var name = el('button', (closed ? '\u25B8 ' : '\u25BE ') + test.n + (again ? ' (continued)' : ''), 'test-name');
  name.type = 'button';
  name.setAttribute('aria-expanded', closed ? 'false' : 'true');
  name.addEventListener('click', function () {
    if (folded.has(index)) { folded.delete(index); } else { folded.add(index); }
    draw();
  });
  box.appendChild(name);
  function stat(label, value, color) {
    if (value === null || value === undefined || value === '') { return; }
    var s = el('span', null, 'stat'), b = el('b');
    s.appendChild(el('span', label));
    if (color) { var d = el('span', null, 'dot'); d.style.background = color; b.appendChild(d); }
    b.appendChild(el('span', value));
    s.appendChild(b);
    box.appendChild(s);
  }
  stat('Tolerance', test.tol === null || test.tol === undefined ? null : test.tol + ' mm');
  stat('Type', test.ty ? typeNames[test.ty] || test.ty : null);
  if (test.c.length) {
    var total = test.c.reduce(function (a, b) { return a + b; }, 0);
    stat('Clashes', num(total));
    data.statuses.forEach(function (s, i) { stat(s, num(test.c[i]), statusColor(s)); });
    if (listed !== total) { stat('Listed', num(listed)); }
  } else { stat('Listed', num(listed)); }
  stat('Status', test.st ? stateNames[test.st] || test.st : null);
  td.appendChild(box);
  tr.appendChild(td);
  return tr;
}

function filtering() {
  return $('search').value.trim() !== '' || pair !== null || filters.some(function (f) { return $(f.id).value !== ''; });
}

// The lines of the table: test headings and clashes, cut into pages of PAGE clashes.
function pagesOf(all) {
  var lines = [], count = new Map();
  if (grouped) {
    var of = new Map(), every = !filtering();
    shown.forEach(function (r) { if (!of.has(r.ti)) { of.set(r.ti, []); } of.get(r.ti).push(r); });
    tests.forEach(function (t, i) {
      var list = of.get(i) || [];
      if (!list.length && !every) { return; }
      count.set(i, list.length);
      lines.push({ head: i });
      if (!folded.has(i)) { list.forEach(function (r) { lines.push({ row: r }); }); }
    });
  } else { shown.forEach(function (r) { lines.push({ row: r }); }); }
  var pages = [], current = [], n = 0, under = null;
  lines.forEach(function (line) {
    if (!all && n === PAGE) {
      pages.push(current);
      current = line.row && grouped ? [{ head: under, again: true }] : [];
      n = 0;
    }
    if (line.row) { n++; } else { under = line.head; }
    current.push(line);
  });
  pages.push(current);
  return { pages: pages, count: count };
}

function draw(all) {
  var cut = pagesOf(all), pages = cut.pages.length;
  page = Math.min(page, pages - 1);
  var fragment = document.createDocumentFragment();
  cut.pages[all ? 0 : page].forEach(function (line) {
    if (!line.row) { fragment.appendChild(heading(line.head, cut.count.get(line.head), line.again)); return; }
    var tr = rowOf(line.row);
    // Paper has no scrolling: a lazy picture would stay empty.
    if (all) { Array.from(tr.getElementsByTagName('img')).forEach(function (i) { i.loading = 'eager'; }); }
    fragment.appendChild(tr);
  });
  var body = $('rows');
  body.textContent = '';
  body.appendChild(fragment);
  $('count').textContent = num(shown.length) + ' of ' + num(rows.length) + ' clashes';
  $('page').textContent = 'Page ' + (page + 1) + ' of ' + pages;
  $('prev').disabled = page === 0;
  $('next').disabled = page >= pages - 1;
  $('pager').hidden = pages <= 1;
  $('empty').hidden = body.childElementCount > 0;
  $('grouped').classList.toggle('on', grouped);
  $('flat').classList.toggle('on', !grouped);
  $('grouped').setAttribute('aria-pressed', grouped ? 'true' : 'false');
  $('flat').setAttribute('aria-pressed', grouped ? 'false' : 'true');
  $('fold').hidden = !grouped || !tests.length;
  $('fold').textContent = folded.size >= tests.length ? 'Expand all' : 'Collapse all';
}

function apply() {
  shown = fitting(null);
  sort();
  page = 0;
  $('pair').hidden = pair === null;
  if (pair !== null) { $('pair').textContent = pair.split('\u0002').map(function (v) { return v === NONE ? '(not set)' : v; }).join(' and ') + ' \u2715'; }
  draw();
  tiles();
  charts();
  sticky();
}

function clear() {
  $('search').value = '';
  pair = null;
  filters.forEach(function (f) { $(f.id).value = ''; });
  apply();
}

function sticky() { document.documentElement.style.setProperty('--bar', $('filters').offsetHeight + 'px'); }

// ---- picture viewer

var viewing = null, from = null;
function steps() { return shown.filter(picture); }
function view(r, opener) {
  viewing = r;
  if (opener) { from = opener; }
  var list = steps(), at = list.indexOf(r);
  $('v_img').src = picture(r);
  $('v_img').alt = 'Clash ' + r.n + ': item 1 red, item 2 green';
  $('v_text').textContent = r.n + ' \u2013 ' + r.t + ' \u2013 ' + r.s + '  (' + (at + 1) + ' of ' + list.length + ')\n'
    + [r.i1 ? 'Red: ' + r.i1 : '', r.i2 ? 'Green: ' + r.i2 : ''].filter(Boolean).join('     ');
  $('v_prev').disabled = at <= 0;
  $('v_next').disabled = at < 0 || at >= list.length - 1;
  if ($('viewer').hidden) {
    $('viewer').hidden = false;
    $('v_close').focus();
  }
}
function step(by) {
  var list = steps(), to = list[list.indexOf(viewing) + by];
  if (to) { view(to); }
}
function shut() {
  $('viewer').hidden = true;
  viewing = null;
  if (from) { from.focus(); }
}
$('viewer').addEventListener('click', function (e) {
  if (e.target.id === 'v_prev') { step(-1); } else if (e.target.id === 'v_next') { step(1); } else { shut(); }
});
document.addEventListener('keydown', function (e) {
  if ($('viewer').hidden) { return; }
  if (e.key === 'Escape') { shut(); }
  else if (e.key === 'ArrowLeft') { step(-1); }
  else if (e.key === 'ArrowRight') { step(1); }
  else if (e.key === 'Tab') { $('v_close').focus(); }
  else { return; }
  e.preventDefault();
});

// ---- start

var dark = window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches;
function theme() { $('theme').textContent = dark ? 'Light' : 'Dark'; }
$('theme').addEventListener('click', function () {
  dark = !dark;
  document.documentElement.setAttribute('data-theme', dark ? 'dark' : 'light');
  theme();
});
theme();

$('title').textContent = data.title;
var ch = data.changes;
$('created').textContent = 'Created ' + data.created + '.'
  + (ch ? (ch.since ? ' Compared with ' + ch.since + '.' : ' ' + ch.note) : '')
  + (data.pictureNote ? ' ' + data.pictureNote : '');
[data.truncation].concat(data.notes).filter(Boolean).forEach(function (n) { $('notes').appendChild(el('div', n, 'note')); });
$('scope').textContent = 'The numbers above count every clash of the tests in this report. The charts and the table hold the '
  + num(rows.length) + ' listed, and follow the filters. Click a number or a bar to filter.';
choices();
head();
apply();

var wait;
$('search').addEventListener('input', function () { clearTimeout(wait); wait = setTimeout(apply, 200); });
filters.forEach(function (f) { $(f.id).addEventListener('change', apply); });
$('pair').addEventListener('click', function () { pair = null; apply(); });
function show(byTest) { grouped = byTest; page = 0; sort(); draw(); sticky(); }
$('grouped').addEventListener('click', function () { show(true); });
$('flat').addEventListener('click', function () { show(false); });
$('fold').addEventListener('click', function () {
  if (folded.size >= tests.length) { folded.clear(); } else { tests.forEach(function (t, i) { folded.add(i); }); }
  page = 0;
  draw();
});
$('clear').addEventListener('click', clear);
function turn(by) { page += by; draw(); $('list').scrollIntoView(); }
$('prev').addEventListener('click', function () { turn(-1); });
$('next').addEventListener('click', function () { turn(1); });
var width = window.innerWidth, resize;
window.addEventListener('resize', function () {
  clearTimeout(resize);
  resize = setTimeout(function () { if (window.innerWidth !== width) { width = window.innerWidth; charts(); sticky(); } }, 200);
});
window.addEventListener('beforeprint', function () { draw(true); });
window.addEventListener('afterprint', function () { draw(); });
})();
";
    }
}
