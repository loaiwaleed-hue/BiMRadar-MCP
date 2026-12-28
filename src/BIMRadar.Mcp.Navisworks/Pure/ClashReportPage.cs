using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BIMRadar.Mcp.Shared;

namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// The HTML report: one file with its data, style and script, so that it can be mailed and opened offline. The data
    /// is escaped JSON and the script puts it on the page as text only: names and comments are not trusted.
    /// </summary>
    public static class ClashReportPage
    {
        public static string Html(Report report)
        {
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\">\n")
              .Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'\">\n")
              .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
              .Append("<title>").Append(ClashReport.Escape(report.Title)).Append("</title>\n<style>").Append(Style).Append("</style></head>\n")
              .Append(Body)
              .Append("<script type=\"application/json\" id=\"data\">").Append(Data(report)).Append("</script>\n")
              .Append("<script>").Append(Script).Append("</script>\n</body></html>\n");
            return sb.ToString();
        }

        /// <summary>
        /// JSON that cannot end its script element: '&lt;', '&gt;' and '&amp;' only occur inside strings and are written as
        /// \u escapes. The serializer already does so for U+2028 and U+2029.
        /// </summary>
        public static string Data(Report report)
        {
            var priorities = new List<object>();
            foreach (ReportPriority p in report.Priorities)
            {
                priorities.Add(new Dictionary<string, object> { { "n", p.Name }, { "c", ClashRuleSet.IsColor(p.Color) ? p.Color : null } });
            }
            var rows = new List<object>(report.Rows.Count);
            foreach (ReportRow r in report.Rows)
            {
                var comments = new List<object>();
                foreach (ReportComment c in r.Notes)
                {
                    comments.Add(new Dictionary<string, object> { { "a", c.Author }, { "w", c.Date }, { "b", c.Body } });
                }
                rows.Add(new Dictionary<string, object>
                {
                    { "t", r.Test }, { "n", r.Name }, { "g", r.Group }, { "s", r.Status }, { "p", r.Priority }, { "a", r.AssignedTo },
                    { "d1", r.Discipline1 }, { "d2", r.Discipline2 },
                    { "i1", r.Item1 }, { "e1", r.Item1ElementId }, { "u1", r.Item1UniqueId },
                    { "i2", r.Item2 }, { "e2", r.Item2ElementId }, { "u2", r.Item2UniqueId },
                    { "lv", r.Level }, { "d", Number(r.DistanceMm) }, { "x", r.X }, { "y", r.Y }, { "z", r.Z }, { "gr", r.Grid }, { "cm", comments }
                });
            }
            string json = Json.Serialize(new Dictionary<string, object>
            {
                { "title", report.Title }, { "created", report.Created }, { "truncation", report.Truncation },
                { "notes", new List<object>(report.Notes.ToArray()) }, { "statuses", new List<object>(ClashStatus.All) },
                { "priorities", priorities }, { "rows", rows }
            });
            return json.Replace("<", "\\u003c").Replace(">", "\\u003e").Replace("&", "\\u0026");
        }

        private static object Number(string text)
        {
            double d;
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? (object)d : null;
        }

        private const string Body = @"<body>
<h1 id='title'></h1>
<p id='created' class='muted'></p>
<div id='notes'></div>
<div id='summary'></div>
<div id='filters'>
<input id='search' type='search' placeholder='Search names, ids, comments'>
<label>Status <select id='f_s'></select></label>
<label>Assigned to <select id='f_a'></select></label>
<label>Priority <select id='f_p'></select></label>
<label>Test <select id='f_t'></select></label>
<label>Discipline <select id='f_dc'></select></label>
<label>Last comment by <select id='f_by'></select></label>
<label><input id='open' type='checkbox'> Only open</label>
<button id='clear' type='button'>Clear</button>
</div>
<div id='count'></div>
<div id='wrap'><table><thead><tr id='head'></tr></thead><tbody id='rows'></tbody></table></div>
<div id='pager'><button id='prev' type='button'>Previous</button><span id='page'></span><button id='next' type='button'>Next</button></div>
<div id='tip' role='status'></div>
<noscript><p>This report needs JavaScript. Open it in Edge or Chrome.</p></noscript>
";

        private const string Style = @"
body{font-family:'Segoe UI',system-ui,sans-serif;font-size:13px;color:#1b1f24;background:#fff;margin:14px}
h1{font-size:20px;margin:0 0 2px}
.muted{color:#5c6670;margin:0 0 8px}
.note{background:#fff3cd;border:1px solid #e0c060;padding:6px 10px;margin:0 0 6px;border-radius:4px}
#summary{margin:8px 0}
#summary div{margin:0 0 4px}
.chip{border:1px solid #b8c0c8;background:#f4f6f8;border-radius:12px;padding:2px 10px;margin:0 4px 4px 0;cursor:pointer;font:inherit}
.chip.on{background:#1f5fbf;border-color:#1f5fbf;color:#fff}
#filters{display:flex;flex-wrap:wrap;gap:8px 12px;align-items:center;margin:8px 0}
#filters select{max-width:180px;font:inherit}
#search{width:230px;font:inherit;padding:3px 6px}
#count{font-weight:600;margin:0 0 6px}
#wrap{overflow-x:auto}
table{border-collapse:collapse;width:100%}
th,td{border-bottom:1px solid #d8dde2;padding:4px 6px;text-align:left;vertical-align:top}
td.wide{overflow-wrap:anywhere}
th{background:#eef1f4;cursor:pointer;user-select:none;position:sticky;top:0}
tbody tr.row:hover{background:#f6f9ff}
td.short{white-space:nowrap}
td.wide{min-width:110px}
.act{max-width:260px}
.act .text{max-height:3.9em;overflow:hidden;white-space:pre-wrap}
.small{color:#5c6670;font-size:11px}
.dot{display:inline-block;width:9px;height:9px;border-radius:50%;margin-right:5px;border:1px solid #555;background:#bbb}
.id{font:inherit;font-size:11px;border:1px solid #b8c0c8;background:#fff;color:#1f5fbf;border-radius:3px;cursor:pointer;padding:0 4px}
.more{font:inherit;width:22px;border:1px solid #b8c0c8;background:#fff;border-radius:3px;cursor:pointer}
tr.details td{background:#f7f8fa;padding:8px 14px}
.comment{margin:0 0 8px;white-space:pre-wrap}
#pager{margin:10px 0;display:flex;gap:10px;align-items:center}
#tip{position:fixed;right:14px;bottom:14px;background:#1b1f24;color:#fff;padding:6px 12px;border-radius:4px;display:none}
@media screen and (max-width:1300px){
body{font-size:12px;margin:10px}
th,td{padding:3px 4px}
td.wide{min-width:80px}
.act{max-width:220px}
}
@media print{
@page{size:landscape;margin:8mm}
body{margin:0;font-size:9px}
#summary,#filters,#pager,#tip,.more{display:none!important}
.small{font-size:8px}
#wrap{overflow:visible}
th{position:static}
td.wide{min-width:0}
th:first-child,td:first-child{display:none}
.id{border:0;padding:0;color:#1b1f24;font-size:8px}
.dot{-webkit-print-color-adjust:exact;print-color-adjust:exact}
tr{page-break-inside:avoid}
}
";

        private const string Script = @"
'use strict';
(function () {
var data = JSON.parse(document.getElementById('data').textContent);
var PAGE = 200;
var NONE = '\u0001none';
var rows = data.rows;
var priorityAt = new Map(), priorityColor = new Map();
data.priorities.forEach(function (p, i) { priorityAt.set(p.n, i); priorityColor.set(p.n, p.c); });
var statusAt = new Map();
data.statuses.forEach(function (s, i) { statusAt.set(s, i); });

function $(id) { return document.getElementById(id); }
function el(tag, text, cls) {
  var e = document.createElement(tag);
  if (text !== undefined && text !== null) { e.textContent = text; }
  if (cls) { e.className = cls; }
  return e;
}
function last(r) { return r.cm.length ? r.cm[r.cm.length - 1] : null; }
rows.forEach(function (r, i) {
  r.i = i;
  var parts = [r.t, r.n, r.g, r.s, r.p, r.a, r.d1, r.d2, r.i1, r.e1, r.u1, r.i2, r.e2, r.u2, r.lv, r.gr];
  r.cm.forEach(function (c) { parts.push(c.a, c.b); });
  r.text = parts.filter(Boolean).join('\n').toLowerCase();
});

var columns = [
  { h: 'Test', v: function (r) { return r.t; }, cls: 'wide' },
  { h: 'Clash', v: function (r) { return r.n; }, cls: 'short' },
  { h: 'Status', v: function (r) { return r.s; }, key: function (r) { return statusAt.has(r.s) ? statusAt.get(r.s) : data.statuses.length; }, cls: 'short' },
  { h: 'Priority', v: function (r) { return r.p; }, key: function (r) { return priorityAt.has(r.p) ? priorityAt.get(r.p) : null; }, mark: true, cls: 'short' },
  { h: 'Assigned to', v: function (r) { return r.a; } },
  { h: 'Action', v: function (r) { var c = last(r); return c ? c.b : ''; }, key: function (r) { var c = last(r); return c && c.w ? Date.parse(c.w.replace(' ', 'T')) : null; }, action: true, cls: 'act wide' },
  { h: 'Discipline 1', v: function (r) { return r.d1; } },
  { h: 'Discipline 2', v: function (r) { return r.d2; } },
  { h: 'Item 1', v: function (r) { return r.i1; }, id: 'e1', cls: 'wide' },
  { h: 'Item 2', v: function (r) { return r.i2; }, id: 'e2', cls: 'wide' },
  { h: 'Level', v: function (r) { return r.lv; } },
  { h: 'Distance (mm)', v: function (r) { return r.d === null ? '' : String(r.d); }, key: function (r) { return r.d; }, cls: 'short' }
];

var filters = [
  { id: 'f_s', get: function (r) { return [r.s]; } },
  { id: 'f_a', get: function (r) { return [r.a]; }, none: '(nobody)' },
  { id: 'f_p', get: function (r) { return [r.p]; }, none: '(no priority)' },
  { id: 'f_t', get: function (r) { return [r.t]; } },
  { id: 'f_dc', get: function (r) { return [r.d1, r.d2]; }, none: '(not set)' },
  { id: 'f_by', get: function (r) { var c = last(r); return [c ? c.a : '']; }, none: '(no comment or author)' }
];
var sortBy = -1, sortDown = false, shown = rows.slice(), page = 0;
var names = new Intl.Collator('en', { numeric: true, sensitivity: 'base' });

function open(r) { return r.s !== 'Approved' && r.s !== 'Resolved'; }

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
    var all = el('option', 'All');
    all.value = '';
    select.appendChild(all);
    list.forEach(function (v) {
      var o = el('option', v === NONE ? (f.none || '(none)') : v);
      o.value = v;
      select.appendChild(o);
    });
  });
}

function apply() {
  var words = $('search').value.toLowerCase().trim();
  var only = $('open').checked;
  var picked = filters.map(function (f) { return { f: f, v: $(f.id).value }; }).filter(function (p) { return p.v !== ''; });
  shown = rows.filter(function (r) {
    if (only && !open(r)) { return false; }
    if (words && r.text.indexOf(words) < 0) { return false; }
    return picked.every(function (p) { return p.f.get(r).some(function (v) { return (v ? v : NONE) === p.v; }); });
  });
  sort();
  page = 0;
  draw();
  chips();
}

function sort() {
  if (sortBy < 0) { shown.sort(function (a, b) { return a.i - b.i; }); return; }
  var c = columns[sortBy], key = c.key || c.v, sign = sortDown ? -1 : 1;
  shown.sort(function (a, b) {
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
  tr.appendChild(el('th', ''));
  columns.forEach(function (c, i) {
    var th = el('th', c.h + (sortBy === i ? (sortDown ? ' \u25BC' : ' \u25B2') : ''));
    th.addEventListener('click', function () {
      sortDown = sortBy === i ? !sortDown : false;
      sortBy = i;
      sort();
      page = 0;
      head();
      draw();
    });
    tr.appendChild(th);
  });
}

function tip(text) {
  var t = $('tip');
  t.textContent = text;
  t.style.display = 'block';
  clearTimeout(tip.timer);
  tip.timer = setTimeout(function () { t.style.display = 'none'; }, 1600);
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
  td.colSpan = columns.length + 1;
  function line(label, value) {
    if (value === null || value === undefined || value === '') { return; }
    var p = el('div');
    p.appendChild(el('strong', label + ': '));
    p.appendChild(el('span', value));
    td.appendChild(p);
  }
  line('Group', r.g);
  line('Grid', r.gr);
  if (r.x !== null) { line('Point (mm)', 'x ' + r.x + ', y ' + r.y + ', z ' + r.z); }
  line('Item 1 UniqueId', r.u1);
  line('Item 2 UniqueId', r.u2);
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
  var first = el('td');
  var more = el('button', '+', 'more');
  more.type = 'button';
  more.title = 'Details';
  var extra = null;
  more.addEventListener('click', function () {
    if (extra) { extra.remove(); extra = null; more.textContent = '+'; return; }
    extra = details(r);
    tr.after(extra);
    more.textContent = '-';
  });
  first.appendChild(more);
  tr.appendChild(first);
  columns.forEach(function (c) {
    var td = el('td', null, c.cls);
    var value = c.v(r) || '';
    if (c.mark && value) {
      var dot = el('span', null, 'dot');
      if (priorityColor.get(value)) { dot.style.background = priorityColor.get(value); }
      td.appendChild(dot);
      td.appendChild(el('span', value));
    } else if (c.action) {
      var note = last(r);
      if (note) {
        td.appendChild(el('div', note.b, 'text'));
        td.appendChild(el('div', [note.a, note.w].filter(Boolean).join(', '), 'small'));
      }
    } else {
      td.appendChild(el('div', value));
      if (c.id && r[c.id]) { td.appendChild(idButton(r[c.id])); }
    }
    tr.appendChild(td);
  });
  return tr;
}

function draw(all) {
  var pages = Math.max(1, Math.ceil(shown.length / PAGE));
  page = Math.min(page, pages - 1);
  var list = all ? shown : shown.slice(page * PAGE, (page + 1) * PAGE);
  var fragment = document.createDocumentFragment();
  list.forEach(function (r) { fragment.appendChild(rowOf(r)); });
  var body = $('rows');
  body.textContent = '';
  body.appendChild(fragment);
  $('count').textContent = shown.length + ' of ' + rows.length + ' clashes';
  $('page').textContent = 'Page ' + (page + 1) + ' of ' + pages;
  $('prev').disabled = page === 0;
  $('next').disabled = page >= pages - 1;
  $('pager').style.display = pages > 1 ? '' : 'none';
}

var chipList = [];
function summary() {
  var box = $('summary');
  [['By status', 0], ['By assigned person', 1]].forEach(function (part) {
    var f = filters[part[1]], counts = new Map();
    rows.forEach(function (r) { var v = f.get(r)[0] || NONE; counts.set(v, (counts.get(v) || 0) + 1); });
    var line = el('div');
    line.appendChild(el('strong', part[0] + ': '));
    var order = Array.from($(f.id).options).map(function (o) { return o.value; }).filter(function (v) { return counts.has(v); });
    order.forEach(function (v) {
      var b = el('button', (v === NONE ? f.none || '(none)' : v) + ' ' + counts.get(v), 'chip');
      b.type = 'button';
      b.addEventListener('click', function () {
        var s = $(f.id);
        s.value = s.value === v ? '' : v;
        apply();
      });
      chipList.push({ b: b, id: f.id, v: v });
      line.appendChild(b);
    });
    box.appendChild(line);
  });
}
function chips() {
  chipList.forEach(function (c) { c.b.classList.toggle('on', $(c.id).value === c.v); });
}

$('title').textContent = data.title;
var openCount = rows.filter(open).length;
$('created').textContent = 'Created ' + data.created + '. ' + rows.length + ' clashes, ' + openCount + ' open.';
[data.truncation].concat(data.notes).filter(Boolean).forEach(function (n) { $('notes').appendChild(el('div', n, 'note')); });
choices();
summary();
head();
draw();

var wait;
$('search').addEventListener('input', function () { clearTimeout(wait); wait = setTimeout(apply, 200); });
filters.forEach(function (f) { $(f.id).addEventListener('change', apply); });
$('open').addEventListener('change', apply);
$('clear').addEventListener('click', function () {
  $('search').value = '';
  $('open').checked = false;
  filters.forEach(function (f) { $(f.id).value = ''; });
  apply();
});
$('prev').addEventListener('click', function () { page--; draw(); window.scrollTo(0, 0); });
$('next').addEventListener('click', function () { page++; draw(); window.scrollTo(0, 0); });
window.addEventListener('beforeprint', function () { draw(true); });
window.addEventListener('afterprint', function () { draw(); });
})();
";
    }
}
