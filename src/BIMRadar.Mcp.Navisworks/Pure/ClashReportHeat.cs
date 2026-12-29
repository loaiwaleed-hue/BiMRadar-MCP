namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// The heatmap of the report page: where in plan the clashes are. Works from the clash points of the list. Same rules as
    /// in ClashReportAssets.cs: no double quote, no address, no markup from data.
    /// </summary>
    public static partial class ClashReportPage
    {
        private const string HeatRules = @"
.heat-tools{display:flex;flex-wrap:wrap;gap:4px 14px;align-items:center;font-size:12px}
.heat-tools .btn{padding:2px 10px}
.heat-tools select{font:inherit;color:var(--ink);background:var(--card);border:1px solid var(--line);border-radius:6px;padding:2px 6px}
.card svg.heat .cell{stroke:var(--card);stroke-width:1}
.card svg.heat{margin-top:12px}
.card svg.heat .floor{fill:none;stroke:var(--line)}
.card svg.heat .empty{fill:var(--line);opacity:.45}
.card svg.heat .on .cell{stroke:var(--ink);stroke-width:2.5}
.card svg.heat [role=button]:hover .cell{stroke:var(--ink);stroke-width:1.5}
.card svg.heat text.dark{fill:#1d1300}
.card svg.heat text{pointer-events:none}
.heat-key{display:flex;align-items:center;gap:8px;margin-top:10px;font-size:11px;color:var(--muted)}
.heat-key i{display:block;width:120px;height:8px;border-radius:4px;background:linear-gradient(90deg,#f7dc7a,#f3a43b,#e4572e,#b3122b)}
";

        private const string HeatScript = @"
// ---- heatmap

var zone = null, heatOpen = true, heatSize = 0;
rows.forEach(function (r) {
  var x = r.x === null || r.x === undefined || r.x === '' ? NaN : Number(r.x), y = r.y === null || r.y === undefined || r.y === '' ? NaN : Number(r.y);
  r.px = isFinite(x) && isFinite(y) ? x / 1000 : null;
  r.py = r.px === null ? null : y / 1000;
});
var heatField = (function () {
  var placed = rows.filter(function (r) { return r.px !== null; });
  if (!placed.length) { return null; }
  // A few clashes far outside must not shrink the building to a dot.
  function range(get) {
    var all = placed.map(get).sort(function (a, b) { return a - b; }), n = all.length;
    var a = all[Math.floor(n * 0.01)], b = all[Math.min(n - 1, Math.ceil(n * 0.99))], room = Math.max((b - a) * 0.5, 5);
    return [Math.max(all[0], a - room), Math.min(all[n - 1], b + room)];
  }
  var x = range(function (r) { return r.px; }), y = range(function (r) { return r.py; });
  return { x: x, y: y, long: Math.max(x[1] - x[0], y[1] - y[0], 1) };
})();
var heatSizes = [0.5, 1, 2, 3, 5, 10, 20, 50, 100, 200, 500];
function square() {
  if (heatSize) { return heatSize; }
  if (!heatField) { return 2; }
  for (var i = 0; i < heatSizes.length; i++) { if (heatField.long / heatSizes[i] <= 24) { return heatSizes[i]; } }
  return Math.ceil(heatField.long / 24);
}
function zoneKey(r) {
  if (!heatField || r.px === null || r.px < heatField.x[0] || r.px > heatField.x[1] || r.py < heatField.y[0] || r.py > heatField.y[1]) { return null; }
  var s = square();
  return Math.floor(r.px / s) + ',' + Math.floor(r.py / s);
}
function common(list, get) {
  var m = new Map(), best = null;
  list.forEach(function (r) { var v = get(r); if (v) { m.set(v, (m.get(v) || 0) + 1); } });
  m.forEach(function (n, v) { if (best === null || n > m.get(best)) { best = v; } });
  return best;
}
function gridOnly(r) { return r.gr ? r.gr.split(' : ')[0] : null; }
function zoneName() {
  var list = rows.filter(function (r) { return zoneKey(r) === zone; }), grid = common(list, gridOnly);
  return grid ? 'Zone near ' + grid : 'Zone';
}
function heatColor(share) {
  var stops = [[247, 220, 122], [243, 164, 59], [228, 87, 46], [179, 18, 43]], at = Math.min(0.9999, Math.max(0, share)) * 3, i = Math.floor(at), t = at - i;
  return 'rgb(' + [0, 1, 2].map(function (k) { return Math.round(stops[i][k] + (stops[i + 1][k] - stops[i][k]) * t); }).join(',') + ')';
}
// The list then holds what the square counted: with the tick on, open clashes only.
function choose(on, key, level) {
  zone = on ? key : null;
  if (level !== undefined) { $('f_lv').value = on ? level : ''; }
  if (heatOpen) { $('f_o').value = on ? 'Open' : ''; }
  apply();
}
function heatRows() { return fitting('zone').filter(function (r) { return !heatOpen || isOpen(r); }); }
// The same place on two levels is two zones.
function worstZones(most) {
  var zones = new Map();
  heatRows().forEach(function (r) {
    var cell = zoneKey(r);
    if (!cell) { return; }
    var k = cell + '\u0002' + (r.lv || NONE);
    if (!zones.has(k)) { zones.set(k, []); }
    zones.get(k).push(r);
  });
  return Array.from(zones.entries()).sort(function (a, b) { return b[1].length - a[1].length; }).slice(0, most).map(function (e) {
    var at = e[0].split('\u0002'), grid = common(e[1], gridOnly), level = at[1] === NONE ? null : at[1];
    function on() { return zone === at[0] && $('f_lv').value === at[1]; }
    return { label: [grid ? 'Near ' + grid : 'Square ' + at[0], level].filter(Boolean).join(', '), list: e[1], on: on, pick: function () { choose(!on(), at[0], at[1]); } };
  });
}

function heatCards() {
  if (!heatField) { return; }
  var c = card('Heatmap: where the clashes are (plan)', 'two'), top3 = el('div', null, 'heat-tools'), head4 = c.querySelector('h2');
  var bar4 = el('div', null, 'card-head');
  c.insertBefore(bar4, head4);
  bar4.appendChild(head4);
  bar4.appendChild(top3);
  var only = el('label'), box = el('input');
  box.type = 'checkbox';
  box.id = 'heat_open';
  box.checked = heatOpen;
  box.addEventListener('change', function () { heatOpen = box.checked; charts(); refresh3d(); $('heat_open').focus(); });
  only.appendChild(box);
  only.appendChild(document.createTextNode('Open clashes only'));
  top3.appendChild(only);
  var size = el('select'), wrap = el('label', 'Square ');
  size.id = 'heat_size';
  [0].concat(heatSizes.filter(function (s) { return heatField.long / s <= 60 && heatField.long / s >= 2; })).forEach(function (s) {
    var o = el('option', s ? s + ' m' : 'automatic');
    o.value = s;
    size.appendChild(o);
  });
  size.value = heatSize;
  size.addEventListener('change', function () { heatSize = Number(size.value); zone = null; apply(); $('heat_size').focus(); });
  wrap.appendChild(size);
  top3.appendChild(wrap);
  if (has3d) {
    var in3 = el('button', '', 'btn');
    in3.type = 'button';
    in3.id = 'heat_3d';
    in3.addEventListener('click', function () { if (heatOn) { heat3d(false); } else { heat3d(true, in3); } });
    top3.appendChild(in3);
    heatButton();
  }

  var s4 = square(), list = heatRows(), cells = new Map(), any = new Set(), outside = 0, max = 0;
  rows.forEach(function (r) { var k = zoneKey(r); if (k) { any.add(k); } });
  list.forEach(function (r) {
    var k = zoneKey(r);
    if (!k) { outside++; return; }
    if (!cells.has(k)) { cells.set(k, []); }
    cells.get(k).push(r);
  });
  cells.forEach(function (l) { max = Math.max(max, l.length); });
  var x0 = Math.floor(heatField.x[0] / s4), x1 = Math.floor(heatField.x[1] / s4), y0 = Math.floor(heatField.y[0] / s4), y1 = Math.floor(heatField.y[1] / s4);
  var nx = x1 - x0 + 1, ny = y1 - y0 + 1, w = inner(c), side = Math.min(w / nx, 460 / ny, 64), left = (w - side * nx) / 2;
  var s = svg('svg', { viewBox: '0 0 ' + w + ' ' + (side * ny), role: 'group', 'aria-label': 'Clashes in plan', 'class': 'heat' });
  c.insertBefore(el('p', 'The floor seen from above, cut into squares of ' + s4 + ' m. The number is how many clashes are in the square; red is the worst.', 'muted'), null);
  c.appendChild(s);
  s.appendChild(svg('rect', { x: left, y: 0, width: side * nx, height: side * ny, rx: 4, 'class': 'floor' }));
  any.forEach(function (key) {
    var at = key.split(',').map(Number), l = cells.get(key) || [], g = svg('g', {}), x = left + (at[0] - x0) * side, y = (y1 - at[1]) * side;
    var fill = svg('rect', { x: x, y: y, width: side, height: side, rx: Math.min(3, side / 6), 'class': l.length ? 'cell' : 'cell empty' });
    g.appendChild(fill);
    if (l.length || zone === key) {
      // The root keeps squares with few clashes apart when one square has very many.
      var share = max > 1 ? Math.sqrt((l.length - 1) / (max - 1)) : 1;
      if (l.length) { fill.style.fill = heatColor(share); }
      if (l.length && side >= 15) {
        g.appendChild(svg('text', { x: x + side / 2, y: y + side / 2 + 4, 'text-anchor': 'middle', 'class': share < 0.6 ? 'dark' : '', style: share < 0.6 ? '' : 'fill:#fff' }, l.length > 999 && side < 34 ? Math.round(l.length / 1000) + 'k' : String(l.length)));
      }
      var levels = counts(l, function (r) { return r.lv; }), lines = Array.from(levels.entries()).sort(function (a, b) { return b[1] - a[1]; }).slice(0, 5)
        .map(function (e) { return (e[0] === NONE ? '(no level)' : e[0]) + ': ' + num(e[1]); });
      button(g, (common(l, gridOnly) ? 'Near ' + common(l, gridOnly) + ': ' : '') + num(l.length) + (l.length === 1 ? ' clash' : ' clashes') + (lines.length ? '\n' + lines.join('\n') : ''), zone === key, function () { choose(zone !== key, key); });
    }
    s.appendChild(g);
  });
  // The chosen square last, so that its frame lies over the others.
  var on = s.querySelector('g.on');
  if (on) { s.appendChild(on); }
  if (max) {
    var key4 = el('div', null, 'heat-key');
    key4.appendChild(el('span', '1'));
    key4.appendChild(el('i'));
    key4.appendChild(el('span', num(max) + (max === 1 ? ' clash' : ' clashes') + ' in a square of ' + s4 + ' m, seen from above'));
    c.appendChild(key4);
  } else { c.appendChild(el('p', heatOpen ? 'No open clash fits the filters.' : 'No clash fits the filters.', 'muted')); }
  c.appendChild(el('p', 'All levels lie over each other; choose a level to see one. Click a square to list its clashes.' + (outside ? ' ' + num(outside) + (outside === 1 ? ' clash is' : ' clashes are') + ' not on the map: far outside, or without a known place.' : ''), 'muted'));

  var worst = worstZones(10);
  if (!worst.length) { bars('Zones with the most clashes', [], 0.5, ''); return; }
  bars('Zones with the most clashes', worst.map(function (z) { return { label: z.label, value: z.list.length, on: z.on(), click: z.pick }; }), 0.55, '');
}

";
    }
}
