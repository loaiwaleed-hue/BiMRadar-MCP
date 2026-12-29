namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// The 3D panel of the report page: body, style and script. Our own small WebGL viewer, so that the page needs nothing
    /// from outside. Same rules as in ClashReportAssets.cs: no double quote, no address, no markup from data.
    /// </summary>
    public static partial class ClashReportPage
    {
        private const string ModelBody = @"<aside id='m3' aria-label='3D model' hidden>
<div class='m3-bar'><b id='m_name'>3D model</b><span class='m3-space'></span>
<button id='m_prev' type='button' class='btn' aria-label='Previous clash'>&#8249;</button><button id='m_next' type='button' class='btn' aria-label='Next clash'>&#8250;</button>
<button id='m_big' type='button' class='btn'>Full page</button><button id='m_close' type='button' class='btn' aria-label='Close the 3D model'>&#10005;</button></div>
<div id='m_who'></div>
<div id='m_stage'><div id='m_panel' hidden></div><canvas id='m_canvas' tabindex='0' aria-label='3D view: drag to turn, right mouse button or Shift to move, wheel to zoom'></canvas><div id='m_zones'></div><div id='m_key' class='heat-key' hidden><span>few</span><i></i><span id='m_most'>many clashes</span></div><p id='m_say' role='status'></p></div>
<div class='m3-bar m3-low'><label>Everything else <input id='m_rest' type='range' min='0' max='100' value='12' aria-label='Everything else, from hidden to solid'></label>
<button id='m_layers' type='button' class='btn' aria-pressed='false'>Layers / section</button><button id='m_plain' type='button' class='btn' aria-pressed='false'>Hide clashes</button><button id='m_heat' type='button' class='btn' aria-pressed='false'>Heatmap</button><button id='m_all' type='button' class='btn'>Whole model</button><button id='m_back' type='button' class='btn'>Back to the clash</button><button id='m_group' type='button' class='btn' hidden>Show all</button>
<span class='muted'>Drag: turn. Right button or Shift: move. Wheel: zoom.</span></div>
</aside>
";

        private const string ModelRules = @"
#m3{position:fixed;z-index:20;top:0;right:0;bottom:0;width:44vw;display:flex;flex-direction:column;background:var(--card);border-left:1px solid var(--line)}
.m3-bar{display:flex;flex-wrap:wrap;gap:8px;align-items:center;padding:10px 14px}
.m3-bar .btn{padding:4px 10px}
.m3-space{flex:1}
.m3-low{border-top:1px solid var(--line)}
.m3-low label{display:flex;align-items:center;gap:8px}
.m3-low .muted{font-size:11px;margin:0}
#m_who{padding:0 14px 10px;min-height:28px}
#m_who .dot{margin-right:6px}
#m_who div{white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
#m_stage{position:relative;flex:1;min-height:0;background:var(--page)}
#m_canvas{position:absolute;inset:0;width:100%;height:100%;cursor:grab;touch-action:none}
#m_canvas:active{cursor:grabbing}
#m_zones button{position:absolute;transform:translate(-50%,-160%);font:inherit;font-size:12px;font-weight:600;color:#fff;border:1.5px solid rgba(255,255,255,.85);box-shadow:0 1px 4px rgba(0,0,0,.5);text-shadow:0 1px 2px rgba(0,0,0,.6);border-radius:12px;padding:2px 9px;cursor:pointer;white-space:nowrap}
#m_zones button::after{content:'';position:absolute;left:50%;top:100%;width:1.5px;height:13px;background:rgba(255,255,255,.85)}
#m_zones button:hover,#m_zones button.on{outline:2px solid var(--accent);outline-offset:1px}
#m_key{position:absolute;left:14px;bottom:10px;margin:0;pointer-events:none;background:var(--card);padding:4px 10px;border-radius:8px}
#m_panel{position:absolute;z-index:2;left:10px;top:10px;bottom:10px;width:270px;max-width:80%;overflow:auto;background:var(--card);border:1px solid var(--line);border-radius:10px;padding:10px 12px;font-size:12px}
#m_panel h4{margin:10px 0 4px;font-size:12px;display:flex;gap:6px;align-items:center}
#m_panel h4 span{flex:1}
#m_panel h4 button{font:inherit;font-size:11px;background:none;border:0;color:var(--accent);cursor:pointer;padding:0 2px}
#m_panel label{display:flex;gap:6px;align-items:flex-start;padding:1px 0;cursor:pointer;overflow-wrap:anywhere}
#m_panel .cut{display:grid;grid-template-columns:52px 1fr;gap:0 6px;align-items:center}
#m_panel .cut input{width:100%}
#m_say{position:absolute;left:14px;right:14px;top:12px;margin:0;color:var(--muted);pointer-events:none}
body.with3d header,body.with3d main{margin-right:44vw}
body.with3d.big3d #m3{width:100vw}
tbody tr.row.in3d td{background:var(--wash)}
@media (min-width:901px){body.with3d .room,body.with3d .wide-only{display:none}body.with3d #tiles{grid-template-columns:repeat(3,minmax(0,1fr))}}
@media (max-width:900px){#m3{width:100vw;top:auto;height:52vh;border-left:0;border-top:1px solid var(--line)}body.with3d header,body.with3d main{margin-right:0}body.with3d main{padding-bottom:56vh}body.with3d.big3d #m3{height:100vh}}
@media print{#m3{display:none!important}body.with3d header,body.with3d main{margin-right:0}}
";

        private const string ModelScript = @"
// ---- 3D model

var packed = $('glb').textContent.trim();
var has3d = packed.length > 0;
var scene = null, starting = false, seen = null, opened3d = null;

function in3d(r) { return has3d && r.m && (r.m[0] >= 0 || r.m[1] >= 0); }
function sideDot(color, text) {
  var d = el('div'), dot = el('span', null, 'dot');
  dot.style.background = color;
  d.appendChild(dot);
  d.appendChild(el('span', text));
  d.title = text;
  return d;
}
function mark3d() {
  Array.from(document.querySelectorAll('tr.in3d')).forEach(function (tr) { tr.classList.remove('in3d'); });
  var tr = seen && !$('m3').hidden ? document.querySelector('tr.row[data-i=\'' + seen.i + '\']') : null;
  if (tr) { tr.classList.add('in3d'); }
}
function with3d() { return shown.filter(in3d); }
// What the cards, the charts and the filters have chosen, in words.
function chosen() {
  var words = filters.filter(function (f) { return $(f.id).value !== ''; }).map(function (f) {
    var v = $(f.id).value;
    return v === NONE ? f.none : f.label ? f.label(v) : v;
  });
  if (pair !== null) { words.push(pairName(pair)); }
  if (zone !== null) { words.push(zoneName()); }
  return words.join(', ');
}
function group3d(still) {
  var list = with3d(), what = chosen();
  $('m_name').textContent = (what ? what + ': ' : '') + num(shown.length) + (shown.length === 1 ? ' clash' : ' clashes') + (list.length < shown.length ? ', ' + num(shown.length - list.length) + ' not in the 3D model' : '');
  var who = $('m_who');
  who.textContent = '';
  if (!heatOn && list.length) {
    who.appendChild(sideDot('#e1233c', 'Item 1'));
    who.appendChild(sideDot('#28c846', 'Item 2'));
  }
  $('m_prev').disabled = true;
  $('m_next').disabled = !list.length;
  $('m_back').disabled = true;
  $('m_group').hidden = true;
  mark3d();
  if (scene && !heatOn) { scene.group(list, still); }
}
// The list has changed: the 3D view shows the same clashes.
function follow3d() {
  if ($('m3').hidden) { return; }
  seen = null;
  plain3d(false);
  group3d(false);
}
function show3d(r, opener) {
  seen = r;
  plain3d(false);
  if (opener) { opened3d = opener; }
  // One clash is easier to read without the heat: its red looks like the red of an element.
  if (r && heatOn) { heat3d(false); }
  if ($('m3').hidden) {
    $('m3').hidden = false;
    document.body.classList.add('with3d');
    $('model3d').textContent = 'Close 3D';
    charts();
    sticky();
  }
  if (r) {
    $('m_name').textContent = r.n;
    var who = $('m_who');
    who.textContent = '';
    who.appendChild(sideDot('#e1233c', r.g1 ? 'Element deleted' : (r.i1 || 'Item 1') + (r.e1 ? '  id ' + r.e1 : '') + (r.m[0] < 0 && !r.g1 ? ' (no shape)' : '')));
    who.appendChild(sideDot('#28c846', r.g2 ? 'Element deleted' : (r.i2 || 'Item 2') + (r.e2 ? '  id ' + r.e2 : '') + (r.m[1] < 0 && !r.g2 ? ' (no shape)' : '')));
  }
  if (r) {
    var list = with3d(), at = list.indexOf(r);
    $('m_prev').disabled = at <= 0;
    $('m_next').disabled = at >= list.length - 1;
    $('m_back').disabled = false;
    $('m_group').hidden = false;
    $('m_group').textContent = 'Show all ' + num(shown.length);
    mark3d();
  } else { group3d(false); }
  if (scene) { if (r || heatOn) { scene.look(r); } return; }
  if (starting) { return; }
  starting = true;
  $('m_say').textContent = 'Opening the 3D model\u2026';
  unpack().then(function (glb) {
    scene = viewer3d($('m_canvas'), glb);
    $('m_say').textContent = '';
    if (heatOn) { refresh3d(); }
    scene.rest(Number($('m_rest').value) / 100);
    if (seen || heatOn) { scene.look(seen); } else { group3d(false); }
    if (plainOn) { scene.plain(true); }
  }).catch(function (e) { $('m_say').textContent = 'The 3D model cannot be shown here: ' + (e && e.message ? e.message : e) + ' Try the newest Edge or Chrome.'; });
}
// The model alone, solid: no colours, no rings, no heat.
var plainOn = false, restBefore = 12;
function plain3d(on) {
  if (on === plainOn) { return; }
  plainOn = on;
  if (on) { if (heatOn) { heat3d(false); } restBefore = $('m_rest').value; }
  $('m_rest').value = on ? 100 : restBefore;
  $('m_plain').textContent = on ? 'Show clashes' : 'Hide clashes';
  $('m_plain').classList.toggle('on', on);
  $('m_plain').setAttribute('aria-pressed', on ? 'true' : 'false');
  if (scene) { scene.rest(Number($('m_rest').value) / 100); scene.plain(on); }
}
function heatButton() {
  var b = $('heat_3d');
  if (b) { b.textContent = heatOn ? 'Turn off heatmap in 3D' : 'Heatmap in 3D'; b.classList.toggle('on', heatOn); }
}
var heatOn = false;
function heat3d(on, opener) {
  heatOn = on;
  $('m_heat').classList.toggle('on', on);
  $('m_heat').setAttribute('aria-pressed', on ? 'true' : 'false');
  heatButton();
  if (on) { show3d(null, opener); }
  refresh3d();
  if (!on && !seen && !$('m3').hidden) { group3d(true); }
}
// The heatmap in the building and the counts on its worst zones follow the filters.
function refresh3d() {
  if (!scene) { return; }
  $('m_zones').textContent = '';
  $('m_key').hidden = !heatOn;
  if (!heatOn) { scene.heat(null, 0, []); return; }
  var list = heatRows().filter(function (r) { return r.at; });
  var worst = worstZones(8), tags = worst.map(function (z) {
    var placed = z.list.filter(function (r) { return r.at; });
    if (!placed.length) { return null; }
    var b = el('button', num(z.list.length));
    b.type = 'button';
    b.title = z.label + ': ' + num(z.list.length) + (z.list.length === 1 ? ' clash' : ' clashes');
    b.setAttribute('aria-label', b.title);
    b.style.background = heatColor(0.35 + 0.65 * z.list.length / worst[0].list.length);
    if (z.on()) { b.classList.add('on'); }
    var at = [0, 1, 2].map(function (k) { return placed.reduce(function (n, r) { return n + r.at[k]; }, 0) / placed.length; });
    b.addEventListener('click', function () {
      var on = !z.on();
      z.pick();
      if (on) { show3d(null); scene.fly(at, square() * 5 + 6); $('m_name').textContent = z.label; }
    });
    $('m_zones').appendChild(b);
    return { node: b, at: at };
  }).filter(Boolean);
  $('m_most').textContent = list.length ? 'many clashes (' + num(list.length) + ' shown' + (heatOpen ? ', open only)' : ')') : 'no clash fits the filters';
  scene.heat(list.map(function (r) { return r.at; }), Math.max(0.8, square() * 0.8), tags);
}
function hide3d() {
  $('m3').hidden = true;
  document.body.classList.remove('with3d', 'big3d');
  $('m_big').textContent = 'Full page';
  $('model3d').textContent = '3D model';
  mark3d();
  charts();
  sticky();
  if (opened3d && document.contains(opened3d)) { opened3d.focus(); }
}
function unpack() {
  if (typeof DecompressionStream !== 'function') { return Promise.reject(new Error('this browser is too old.')); }
  return new Promise(function (done) { setTimeout(done, 30); }).then(function () {
    var text = atob(packed), bytes = new Uint8Array(text.length);
    for (var i = 0; i < text.length; i++) { bytes[i] = text.charCodeAt(i); }
    packed = '';
    return new Response(new Blob([bytes]).stream().pipeThrough(new DecompressionStream('gzip'))).arrayBuffer();
  });
}

function viewer3d(canvas, file) {
  var head3 = new DataView(file);
  if (head3.getUint32(0, true) !== 0x46546C67) { throw new Error('the model is damaged.'); }
  var jsonLength = head3.getUint32(12, true), start = 20 + jsonLength + 8;
  var model = JSON.parse(new TextDecoder().decode(new Uint8Array(file, 20, jsonLength)));
  var gl = canvas.getContext('webgl2', { antialias: true, alpha: false, powerPreference: 'high-performance' });
  if (!gl) { throw new Error('3D graphics (WebGL 2) are switched off.'); }

  function shader(kind, text) {
    var s = gl.createShader(kind);
    gl.shaderSource(s, '#version 300 es\nprecision highp float;\n' + text);
    gl.compileShader(s);
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) { throw new Error(gl.getShaderInfoLog(s)); }
    return s;
  }
  function program(vertex, fragment) {
    var p = gl.createProgram(), out = { id: p };
    gl.attachShader(p, shader(gl.VERTEX_SHADER, vertex));
    gl.attachShader(p, shader(gl.FRAGMENT_SHADER, fragment));
    gl.bindAttribLocation(p, 0, 'a');
    gl.linkProgram(p);
    if (!gl.getProgramParameter(p, gl.LINK_STATUS)) { throw new Error(gl.getProgramInfoLog(p)); }
    for (var i = 0; i < gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS); i++) { var u = gl.getActiveUniform(p, i).name; out[u] = gl.getUniformLocation(p, u); }
    return out;
  }
  // The normal comes from the slope of the surface on the screen: the file needs none.
  var solid = program(
    'in vec3 a; uniform vec3 move, size; uniform mat4 view, lens; out vec3 at, place; void main(){ place = a * size + move; vec4 p = view * vec4(place, 1.0); at = p.xyz; gl_Position = lens * p; }',
    'in vec3 at, place; uniform vec3 cutlow, cuthigh; uniform vec2 face; uniform vec4 color, near; uniform highp sampler3D heat; uniform vec3 low, wide; uniform vec2 hot; out vec4 o; vec3 ramp(float t){ vec3 a = vec3(0.97, 0.86, 0.48), b = vec3(0.95, 0.64, 0.23), c = vec3(0.89, 0.34, 0.18), d = vec3(0.74, 0.05, 0.16); return t < 0.33 ? mix(a, b, t * 3.0) : t < 0.66 ? mix(b, c, t * 3.0 - 1.0) : mix(c, d, clamp(t * 3.0 - 2.0, 0.0, 1.0)); } void main(){ vec3 q = vec3(dot(place.xy, face), dot(place.xy, vec2(-face.y, face.x)), place.z); if (any(lessThan(q, cutlow)) || any(greaterThan(q, cuthigh))) { discard; } vec3 n = normalize(cross(dFdx(at), dFdy(at))); float l = 0.45 + 0.55 * abs(dot(n, normalize(vec3(0.25, 0.45, 1.0)))); float far = near.w * smoothstep(5.0, 16.0, distance(place, near.xyz)); o = vec4(color.rgb * l, color.a * (1.0 - 0.8 * far)); if (hot.y > 0.0) { float h = texture(heat, (place - low) / wide).r; if (h < hot.x || h >= hot.y) { discard; } o = vec4(ramp((h - 0.1) / 0.8) * (0.7 + 0.3 * l), smoothstep(0.04, 0.62, h) * 0.9 + 0.02); } }');
  var spot = program(
    'in vec3 a; uniform float dot; uniform mat4 view, lens; void main(){ gl_Position = lens * view * vec4(a, 1.0); gl_PointSize = dot; }',
    'out vec4 o; void main(){ float d = length(gl_PointCoord - 0.5) * 2.0; if (d > 1.0 || d < 0.62) { discard; } o = vec4(1.0, 0.78, 0.1, 1.0); }');

  var bin = gl.createBuffer(), ind = gl.createBuffer();
  var body = new Uint8Array(file, start);
  gl.bindBuffer(gl.ARRAY_BUFFER, bin);
  gl.bufferData(gl.ARRAY_BUFFER, body, gl.STATIC_DRAW);
  var parts = [], low = [1e9, 1e9, 1e9], high = [-1e9, -1e9, -1e9];
  model.nodes.forEach(function (n) {
    if (n.mesh === undefined) { return; }
    var use = model.meshes[n.mesh].primitives[0], p = model.accessors[use.attributes.POSITION], c = model.accessors[use.indices];
    var vao = gl.createVertexArray();
    gl.bindVertexArray(vao);
    gl.bindBuffer(gl.ARRAY_BUFFER, bin);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 3, gl.SHORT, true, 8, model.bufferViews[p.bufferView].byteOffset);
    gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ind);
    parts.push({ vao: vao, count: c.count, kind: c.componentType, from: model.bufferViews[c.bufferView].byteOffset, move: n.translation, size: n.scale, f: n.extras && n.extras.f || '', l: n.extras && n.extras.l || '', c: n.extras && n.extras.c || '' });
    for (var k = 0; k < 3; k++) { low[k] = Math.min(low[k], n.translation[k] - n.scale[k]); high[k] = Math.max(high[k], n.translation[k] + n.scale[k]); }
  });
  // How dense the clashes are in space, soft at the edges: the shader colours every surface with it.
  var cloud = gl.createTexture(), heated = false, tags = [], wide = [1, 1, 1];
  function field(n, bytes) {
    gl.bindTexture(gl.TEXTURE_3D, cloud);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
    gl.texImage3D(gl.TEXTURE_3D, 0, gl.R8, n[0], n[1], n[2], 0, gl.RED, gl.UNSIGNED_BYTE, bytes);
    [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T, gl.TEXTURE_WRAP_R].forEach(function (k) { gl.texParameteri(gl.TEXTURE_3D, k, gl.CLAMP_TO_EDGE); });
    gl.texParameteri(gl.TEXTURE_3D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_3D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
  }
  field([1, 1, 1], new Uint8Array(1));
  function heat(points, soft, labels) {
    tags = labels;
    heated = !!points && points.length > 0;
    if (heated) {
      wide = [0, 1, 2].map(function (k) { return Math.max(high[k] - low[k], 0.1); });
      var step = Math.max(Math.max(wide[0], wide[1], wide[2]) / 110, soft / 2.2), n = wide.map(function (v) { return Math.max(2, Math.ceil(v / step)); });
      var sums = new Float32Array(n[0] * n[1] * n[2]), size = [0, 1, 2].map(function (k) { return wide[k] / n[k]; }), most = 0;
      var reach = [0, 1, 2].map(function (k) { return Math.ceil(2.6 * Math.max(soft, step) / size[k]); }), fall = 1 / (2 * Math.max(soft, step) * Math.max(soft, step));
      points.forEach(function (p) {
        var c = [0, 1, 2].map(function (k) { return (p[k] - low[k]) / size[k] - 0.5; });
        for (var z = Math.max(0, Math.ceil(c[2] - reach[2])); z <= Math.min(n[2] - 1, c[2] + reach[2]); z++) {
          for (var y = Math.max(0, Math.ceil(c[1] - reach[1])); y <= Math.min(n[1] - 1, c[1] + reach[1]); y++) {
            for (var x = Math.max(0, Math.ceil(c[0] - reach[0])); x <= Math.min(n[0] - 1, c[0] + reach[0]); x++) {
              var dx = (x - c[0]) * size[0], dy = (y - c[1]) * size[1], dz = (z - c[2]) * size[2], i = x + n[0] * (y + n[1] * z);
              sums[i] += Math.exp(-(dx * dx + dy * dy + dz * dz) * fall);
              if (sums[i] > most) { most = sums[i]; }
            }
          }
        }
      });
      var bytes = new Uint8Array(sums.length);
      for (var i = 0; i < sums.length; i++) { bytes[i] = Math.round(255 * Math.pow(sums[i] / most, 0.8)); }
      field(n, bytes);
    }
    ask();
  }
  // The clash points that get a ring.
  var ringArray = gl.createVertexArray(), ringBuffer = gl.createBuffer(), rings = 0;
  gl.bindVertexArray(ringArray);
  gl.bindBuffer(gl.ARRAY_BUFFER, ringBuffer);
  gl.enableVertexAttribArray(0);
  gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 0, 0);
  var ringed = [];
  // X and Y of the section run along the walls: the direction most upright surface faces, to a quarter turn.
  var face = (function () {
    var data = new DataView(file, start), sums = new Float64Array(90);
    model.nodes.forEach(function (n) {
      if (n.mesh === undefined) { return; }
      var use = model.meshes[n.mesh].primitives[0], c = model.accessors[use.indices];
      var at = model.bufferViews[model.accessors[use.attributes.POSITION].bufferView].byteOffset, from = model.bufferViews[c.bufferView].byteOffset;
      var long = c.componentType === 5125, every = 3 * Math.max(1, Math.floor(c.count / 3000));
      function corner(i) {
        var v = long ? data.getUint32(from + i * 4, true) : data.getUint16(from + i * 2, true);
        return [0, 1, 2].map(function (k) { return data.getInt16(at + v * 8 + k * 2, true) / 32767 * n.scale[k]; });
      }
      for (var i = 0; i + 2 < c.count; i += every) {
        var a = corner(i), b = corner(i + 1), d = corner(i + 2);
        var u = [b[0] - a[0], b[1] - a[1], b[2] - a[2]], w = [d[0] - a[0], d[1] - a[1], d[2] - a[2]];
        var x = u[1] * w[2] - u[2] * w[1], y = u[2] * w[0] - u[0] * w[2], z = u[0] * w[1] - u[1] * w[0], flat = Math.hypot(x, y);
        if (Math.abs(z) < 0.2 * flat) { sums[Math.floor((Math.atan2(y, x) * 180 / Math.PI + 360.5) % 90)] += flat; }
      }
    });
    var best = 0, i, weight = 0, shift = 0;
    for (i = 1; i < 90; i++) { if (sums[i] > sums[best]) { best = i; } }
    for (i = -2; i <= 2; i++) { var s = sums[(best + i + 90) % 90]; weight += s; shift += i * s; }
    var angle = weight ? (best + shift / weight) : 0;
    if (angle > 45) { angle -= 90; }
    return [Math.cos(angle * Math.PI / 180), Math.sin(angle * Math.PI / 180)];
  }());
  function turned(p) { return [p[0] * face[0] + p[1] * face[1], p[1] * face[0] - p[0] * face[1], p[2]]; }
  // The box of the model as the section sees it.
  var cutFrom = [1e9, 1e9, low[2]], cutTo = [-1e9, -1e9, high[2]];
  model.nodes.forEach(function (n) {
    if (n.mesh === undefined) { return; }
    [-1, 1].forEach(function (i) { [-1, 1].forEach(function (j) {
      var q = turned([n.translation[0] + i * n.scale[0], n.translation[1] + j * n.scale[1], 0]);
      [0, 1].forEach(function (k) { cutFrom[k] = Math.min(cutFrom[k], q[k]); cutTo[k] = Math.max(cutTo[k], q[k]); });
    }); });
  });
  function inside(p) { var q = turned(p); return [0, 1, 2].every(function (k) { return q[k] >= cutLow[k] && q[k] <= cutHigh[k]; }); }
  function ring3(points) {
    ringed = points;
    points = points.filter(inside);
    rings = points.length;
    gl.bindBuffer(gl.ARRAY_BUFFER, ringBuffer);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([].concat.apply([], points)), gl.STATIC_DRAW);
  }
  gl.bindVertexArray(null);
  gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ind);
  gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, body, gl.STATIC_DRAW);
  var whole = Math.max(1, Math.hypot(high[0] - low[0], high[1] - low[1], high[2] - low[2]) / 2);

  // What is switched off (files, levels, categories) and the section, as shares of the box of the model.
  var off = { f: new Set(), l: new Set(), c: new Set() }, cut = [[0, 1], [0, 1], [0, 1]], cutLow = [-1e9, -1e9, -1e9], cutHigh = [1e9, 1e9, 1e9];
  function section() {
    for (var k = 0; k < 3; k++) {
      cutLow[k] = cut[k][0] <= 0 ? -1e9 : cutFrom[k] + (cutTo[k] - cutFrom[k]) * cut[k][0];
      cutHigh[k] = cut[k][1] >= 1 ? 1e9 : cutFrom[k] + (cutTo[k] - cutFrom[k]) * cut[k][1];
    }
    ring3(ringed);
    ask();
  }
  // A clash that is clicked must be seen: what hides it is taken back.
  function unhide(r) {
    var own = r.m.filter(function (i) { return i >= 0; }).map(function (i) { return parts[i]; }), changed = false;
    own.forEach(function (p) { ['f', 'l', 'c'].forEach(function (k) { if (off[k].delete(p[k])) { changed = true; } }); });
    if (r.at && !inside(r.at)) { cut = [[0, 1], [0, 1], [0, 1]]; section(); changed = true; }
    if (changed) { panel(); }
  }
  function panel() {
    var box = $('m_panel');
    box.textContent = '';
    var reset = el('button', 'Show everything');
    reset.type = 'button';
    reset.className = 'btn';
    reset.addEventListener('click', function () { off.f.clear(); off.l.clear(); off.c.clear(); cut = [[0, 1], [0, 1], [0, 1]]; section(); panel(); });
    box.appendChild(reset);
    [['f', 'Linked files'], ['l', 'Levels'], ['c', 'Categories']].forEach(function (g) {
      var k = g[0], names = Array.from(new Set(parts.map(function (p) { return p[k]; }))).sort();
      var head = el('h4');
      head.appendChild(el('span', g[1]));
      [['All', false], ['None', true]].forEach(function (b) {
        var button = el('button', b[0]);
        button.type = 'button';
        button.addEventListener('click', function () { off[k] = new Set(b[1] ? names : []); panel(); ask(); });
        head.appendChild(button);
      });
      box.appendChild(head);
      names.forEach(function (name) {
        var label = el('label'), check = el('input');
        check.type = 'checkbox';
        check.checked = !off[k].has(name);
        check.addEventListener('change', function () { if (check.checked) { off[k].delete(name); } else { off[k].add(name); } ask(); });
        label.appendChild(check);
        label.appendChild(el('span', name || '(not named)'));
        box.appendChild(label);
      });
    });
    var title = el('h4');
    title.appendChild(el('span', 'Section'));
    box.appendChild(title);
    [[2, 'Height'], [0, 'X'], [1, 'Y']].forEach(function (axis) {
      var grid = el('div', null, 'cut');
      ['from', 'to'].forEach(function (end, i) {
        var range = el('input');
        range.type = 'range';
        range.min = 0;
        range.max = 1000;
        range.value = Math.round(cut[axis[0]][i] * 1000);
        range.setAttribute('aria-label', axis[1] + ' section ' + end);
        range.addEventListener('input', function () { cut[axis[0]][i] = range.value / 1000; section(); });
        grid.appendChild(el('span', axis[1] + ' ' + end));
        grid.appendChild(range);
      });
      box.appendChild(grid);
    });
  }
  var camera = { x: 0, y: 0, z: 0, away: whole * 2.4, turn: -0.75, tilt: 0.55 }, row = null, point = null, reds = new Set(), greens = new Set(), rest = 0.12, plain = false, asked = false, moving = 0;
  function middle() { return [(low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2]; }
  function ask() { if (!asked) { asked = true; requestAnimationFrame(paint); } }

  function axes() {
    var ct = Math.cos(camera.turn), st = Math.sin(camera.turn), cp = Math.cos(camera.tilt), sp = Math.sin(camera.tilt);
    return { right: [ct, st, 0], up: [-st * sp, ct * sp, cp], back: [st * cp, -ct * cp, sp] };
  }
  function paint() {
    asked = false;
    var ratio = Math.min(window.devicePixelRatio || 1, 2), w = Math.round(canvas.clientWidth * ratio), h = Math.round(canvas.clientHeight * ratio);
    if (!w || !h) { return; }
    if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
    var bg = getComputedStyle(document.documentElement).getPropertyValue('--page').trim(), n = parseInt(bg.slice(1), 16);
    var light = (n >> 16 & 255) > 128;
    gl.viewport(0, 0, w, h);
    gl.clearColor((n >> 16 & 255) / 255, (n >> 8 & 255) / 255, (n & 255) / 255, 1);
    gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
    var a = axes(), eye = [camera.x + a.back[0] * camera.away, camera.y + a.back[1] * camera.away, camera.z + a.back[2] * camera.away];
    function dot3(p, q) { return p[0] * q[0] + p[1] * q[1] + p[2] * q[2]; }
    var view = new Float32Array([a.right[0], a.up[0], a.back[0], 0, a.right[1], a.up[1], a.back[1], 0, a.right[2], a.up[2], a.back[2], 0, -dot3(a.right, eye), -dot3(a.up, eye), -dot3(a.back, eye), 1]);
    var near = Math.max(0.02, camera.away / 200), far = camera.away + whole * 4 + 10, f = 1 / Math.tan(0.4);
    if (w < h) { f *= w / h; }
    var lens = new Float32Array([f * h / w, 0, 0, 0, 0, f, 0, 0, 0, 0, (far + near) / (near - far), -1, 0, 0, 2 * far * near / (near - far), 0]);
    gl.useProgram(solid.id);
    gl.uniformMatrix4fv(solid.view, false, view);
    gl.uniformMatrix4fv(solid.lens, false, lens);
    gl.enable(gl.DEPTH_TEST);
    gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
    gl.uniform3fv(solid.cutlow, cutLow);
    gl.uniform3fv(solid.cuthigh, cutHigh);
    gl.uniform2fv(solid.face, face);
    function draw3(p, r, g, b, alpha) {
      if (off.f.has(p.f) || off.l.has(p.l) || off.c.has(p.c)) { return; }
      gl.uniform3fv(solid.move, p.move);
      gl.uniform3fv(solid.size, p.size);
      gl.uniform4f(solid.color, r, g, b, alpha);
      gl.bindVertexArray(p.vao);
      gl.drawElements(gl.TRIANGLES, p.count, p.kind, p.from);
    }
    var lit = !heated && !plain && reds.size + greens.size > 0;
    function pair3(alpha) {
      if (!lit) { return; }
      reds.forEach(function (p) { draw3(p, 0.95, 0.17, 0.26, alpha); });
      greens.forEach(function (p) { draw3(p, 0.17, 0.82, 0.3, alpha); });
    }
    var grey = light ? 0.45 : 0.75, others = lit || heated || plain ? rest : Math.max(rest, 0.35);
    var clear = others < 0.985;
    gl.disable(gl.BLEND);
    gl.depthMask(true);
    gl.depthFunc(gl.LEQUAL);
    if (!clear) { pair3(1); }
    if (others > 0.005) {
      // Far from the clash the rest is fainter still.
      if (point && clear && !heated && !plain) { gl.uniform4f(solid.near, point[0], point[1], point[2], 1); } else { gl.uniform4f(solid.near, 0, 0, 0, 0); }
      if (clear) { gl.enable(gl.BLEND); gl.depthMask(false); }
      parts.forEach(function (p) { if (!lit || !reds.has(p) && !greens.has(p)) { draw3(p, grey, grey, grey * 1.04, heated && clear ? others * 0.4 : others); } });
      if (heated) {
        // The hotter the later: a bad zone shines through what is in front of it.
        gl.uniform3fv(solid.low, low);
        gl.uniform3fv(solid.wide, wide);
        gl.enable(gl.BLEND);
        gl.depthMask(false);
        [[0.08, 0.3], [0.3, 0.5], [0.5, 0.7], [0.7, 1.1]].forEach(function (band) {
          gl.uniform2f(solid.hot, band[0], band[1]);
          parts.forEach(function (p) { draw3(p, 1, 1, 1, 1); });
        });
      }
    }
    gl.uniform4f(solid.near, 0, 0, 0, 0);
    gl.uniform2f(solid.hot, 0, 0);
    // After the see-through rest, so that nothing dims the two.
    if (clear) { gl.disable(gl.BLEND); gl.depthMask(true); pair3(1); }
    // What one element hides of the other shines through a little.
    gl.enable(gl.BLEND);
    gl.depthMask(false);
    gl.depthFunc(gl.GREATER);
    pair3(row ? 0.28 : 0.14);
    if (rings && !heated && !plain) {
      gl.disable(gl.DEPTH_TEST);
      gl.useProgram(spot.id);
      gl.uniformMatrix4fv(spot.view, false, view);
      gl.uniformMatrix4fv(spot.lens, false, lens);
      gl.uniform1f(spot.dot, (rings === 1 ? 26 : rings <= 300 ? 13 : 8) * ratio / (ratio > 1 ? 1.4 : 1));
      gl.bindVertexArray(ringArray);
      gl.drawArrays(gl.POINTS, 0, rings);
    }
    gl.depthMask(true);
    gl.bindVertexArray(null);
    // The counts lie over the picture; one that would cover a larger one is left out.
    var taken = [];
    tags.forEach(function (t) {
      var d = [t.at[0] - eye[0], t.at[1] - eye[1], t.at[2] - eye[2]], deep = -dot3(d, a.back);
      var x = (dot3(d, a.right) * f * h / w / deep + 1) / 2 * canvas.clientWidth, y = (1 - dot3(d, a.up) * f / deep) / 2 * canvas.clientHeight;
      var free = deep > near && x > 10 && y > 10 && x < canvas.clientWidth - 10 && y < canvas.clientHeight - 10 && taken.every(function (q) { return Math.abs(q[0] - x) > 44 || Math.abs(q[1] - y) > 24; });
      t.node.hidden = !free;
      if (free) { taken.push([x, y]); t.node.style.left = x + 'px'; t.node.style.top = y + 'px'; }
    });
  }

  function go(to) {
    var from = Object.assign({}, camera), begun = performance.now(), mine = ++moving;
    var quick = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    // The short way round.
    to.turn = from.turn + Math.atan2(Math.sin(to.turn - from.turn), Math.cos(to.turn - from.turn));
    (function next() {
      if (mine !== moving) { return; }
      var t = quick ? 1 : Math.min(1, (performance.now() - begun) / 350), s = t * t * (3 - 2 * t);
      Object.keys(to).forEach(function (k) { camera[k] = from[k] + (to[k] - from[k]) * s; });
      ask();
      if (t < 1) { requestAnimationFrame(next); }
    })();
  }
  function all3() { var m = middle(); go({ x: m[0], y: m[1], z: m[2], away: whole * 2.4, turn: -0.75, tilt: 0.55 }); }
  // An element that is item 1 here and item 2 there is red.
  function light3(list) {
    reds = new Set();
    greens = new Set();
    list.forEach(function (r) { if (r.m[0] >= 0) { reds.add(parts[r.m[0]]); } });
    list.forEach(function (r) { if (r.m[1] >= 0 && !reds.has(parts[r.m[1]])) { greens.add(parts[r.m[1]]); } });
    ring3(list.filter(function (r) { return r.at; }).map(function (r) { return r.at; }));
    ask();
  }
  // Many clashes at once, the camera so far away that all their places are seen.
  function group(list, still) {
    row = null;
    point = null;
    light3(list);
    if (still) { return; }
    if (!list.length) { all3(); return; }
    var a = [1e9, 1e9, 1e9], b = [-1e9, -1e9, -1e9];
    list.forEach(function (r) {
      var at = r.at || parts[r.m[0] >= 0 ? r.m[0] : r.m[1]].move;
      for (var k = 0; k < 3; k++) { a[k] = Math.min(a[k], at[k]); b[k] = Math.max(b[k], at[k]); }
    });
    go({ x: (a[0] + b[0]) / 2, y: (a[1] + b[1]) / 2, z: (a[2] + b[2]) / 2, away: Math.min(whole * 2.4, Math.hypot(b[0] - a[0], b[1] - a[1], b[2] - a[2]) * 1.3 + 5), turn: -0.75, tilt: 0.55 });
  }
  function look(r) {
    row = r || null;
    if (r) { unhide(r); }
    point = r && r.at ? r.at : null;
    light3(r ? [r] : []);
    if (!r) { all3(); return; }
    var own = r.m.filter(function (i) { return i >= 0; }).map(function (i) { return parts[i]; }), at = point || own[0].move;
    var small = Math.min.apply(null, own.map(function (p) { return Math.hypot(p.size[0], p.size[1], p.size[2]); }));
    go({ x: at[0], y: at[1], z: at[2], away: Math.max(2.5, Math.min(14, small * 3.2)), turn: -0.75, tilt: 0.55 });
  }

  var fingers = new Map(), gap = 0;
  function drag(dx, dy, shift) {
    moving++;
    if (shift) {
      var a = axes(), step = camera.away * 0.85 / canvas.clientHeight;
      ['x', 'y', 'z'].forEach(function (k, i) { camera[k] += (-dx * a.right[i] + dy * a.up[i]) * step; });
    } else {
      camera.turn -= dx * 0.008;
      camera.tilt = Math.max(-1.55, Math.min(1.55, camera.tilt + dy * 0.008));
    }
    ask();
  }
  function zoom(by) { moving++; camera.away = Math.max(0.1, Math.min(whole * 8, camera.away * by)); ask(); }
  canvas.addEventListener('pointerdown', function (e) { canvas.setPointerCapture(e.pointerId); fingers.set(e.pointerId, { x: e.clientX, y: e.clientY }); gap = 0; });
  canvas.addEventListener('pointermove', function (e) {
    var f = fingers.get(e.pointerId);
    if (!f) { return; }
    var dx = e.clientX - f.x, dy = e.clientY - f.y;
    f.x = e.clientX;
    f.y = e.clientY;
    if (fingers.size === 2) {
      var two = Array.from(fingers.values()), now = Math.hypot(two[0].x - two[1].x, two[0].y - two[1].y);
      if (gap && now) { zoom(gap / now); }
      gap = now;
      drag(dx / 2, dy / 2, true);
    } else { drag(dx, dy, e.shiftKey || (e.buttons & 6) !== 0); }
  });
  ['pointerup', 'pointercancel'].forEach(function (k) { canvas.addEventListener(k, function (e) { fingers.delete(e.pointerId); gap = 0; }); });
  canvas.addEventListener('contextmenu', function (e) { e.preventDefault(); });
  canvas.addEventListener('wheel', function (e) { e.preventDefault(); zoom(Math.exp(Math.max(-60, Math.min(60, e.deltaY * (e.deltaMode ? 20 : 1))) * 0.004)); }, { passive: false });
  canvas.addEventListener('keydown', function (e) {
    var keys = { ArrowLeft: [-20, 0], ArrowRight: [20, 0], ArrowUp: [0, -20], ArrowDown: [0, 20] };
    if (keys[e.key]) { drag(keys[e.key][0], keys[e.key][1], e.shiftKey); } else if (e.key === '+' || e.key === '=') { zoom(0.85); } else if (e.key === '-') { zoom(1.18); } else { return; }
    e.preventDefault();
  });
  canvas.addEventListener('webglcontextlost', function (e) { e.preventDefault(); $('m_say').textContent = 'The 3D view stopped (graphics memory). Open the report again.'; });
  new ResizeObserver(ask).observe(canvas);
  panel();
  return { panel: panel, look: look, group: group, plain: function (on) { plain = on; ask(); }, whole: all3, heat: heat, fly: function (at, away) { row = null; point = null; go({ x: at[0], y: at[1], z: at[2], away: away, turn: -0.75, tilt: 0.6 }); }, paint: ask, rest: function (v) { rest = v; ask(); }, count: parts.length };
}

$('model3d').hidden = !has3d;
$('model3d').addEventListener('click', function () { if ($('m3').hidden) { show3d(seen, $('model3d')); } else { hide3d(); } });
$('m_close').addEventListener('click', hide3d);
$('m_all').addEventListener('click', function () { if (scene) { scene.whole(); } });
$('m_heat').addEventListener('click', function () { if (heatOn) { heat3d(false); } else { heat3d(true); } });
$('m_plain').addEventListener('click', function () { plain3d(!plainOn); });
$('m_layers').addEventListener('click', function () {
  var open = $('m_panel').hidden;
  $('m_panel').hidden = !open;
  $('m_layers').classList.toggle('on', open);
  $('m_layers').setAttribute('aria-pressed', open ? 'true' : 'false');
});
$('m_group').addEventListener('click', function () { seen = null; group3d(false); });
$('m_back').addEventListener('click', function () { if (scene) { scene.look(seen); } });
$('m_rest').addEventListener('input', function () { if (scene) { scene.rest(Number($('m_rest').value) / 100); } });
$('m_big').addEventListener('click', function () {
  var big = document.body.classList.toggle('big3d');
  $('m_big').textContent = big ? 'Beside the list' : 'Full page';
});
function step3d(by) {
  var list = with3d(), to = list[list.indexOf(seen) + by];
  if (to) { show3d(to); var tr = document.querySelector('tr.in3d'); if (tr) { tr.scrollIntoView({ block: 'center' }); } }
}
$('m_prev').addEventListener('click', function () { step3d(-1); });
$('m_next').addEventListener('click', function () { step3d(1); });

";
    }
}
