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
<div id='m_stage'><canvas id='m_canvas' tabindex='0' aria-label='3D view: drag to turn, right mouse button or Shift to move, wheel to zoom'></canvas><p id='m_say' role='status'></p></div>
<div class='m3-bar m3-low'><label>Everything else <input id='m_rest' type='range' min='0' max='100' value='12' aria-label='Everything else, from hidden to solid'></label>
<button id='m_all' type='button' class='btn'>Whole model</button><button id='m_back' type='button' class='btn'>Back to the clash</button>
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
function show3d(r, opener) {
  seen = r;
  if (opener) { opened3d = opener; }
  if ($('m3').hidden) {
    $('m3').hidden = false;
    document.body.classList.add('with3d');
    $('model3d').textContent = 'Close 3D';
    charts();
    sticky();
  }
  $('m_name').textContent = r ? r.n : '3D model';
  var who = $('m_who');
  who.textContent = '';
  if (r) {
    who.appendChild(sideDot('#e1233c', r.g1 ? 'Element deleted' : (r.i1 || 'Item 1') + (r.e1 ? '  id ' + r.e1 : '') + (r.m[0] < 0 && !r.g1 ? ' (no shape)' : '')));
    who.appendChild(sideDot('#28c846', r.g2 ? 'Element deleted' : (r.i2 || 'Item 2') + (r.e2 ? '  id ' + r.e2 : '') + (r.m[1] < 0 && !r.g2 ? ' (no shape)' : '')));
  }
  var list = with3d(), at = r ? list.indexOf(r) : -1;
  $('m_prev').disabled = at <= 0;
  $('m_next').disabled = at >= list.length - 1;
  $('m_back').disabled = !r;
  mark3d();
  if (scene) { scene.look(r); return; }
  if (starting) { return; }
  starting = true;
  $('m_say').textContent = 'Opening the 3D model\u2026';
  unpack().then(function (glb) {
    scene = viewer3d($('m_canvas'), glb);
    $('m_say').textContent = '';
    scene.look(seen);
  }).catch(function (e) { $('m_say').textContent = 'The 3D model cannot be shown here: ' + (e && e.message ? e.message : e) + ' Try the newest Edge or Chrome.'; });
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
    'in vec3 at, place; uniform vec4 color, near; out vec4 o; void main(){ vec3 n = normalize(cross(dFdx(at), dFdy(at))); float l = 0.45 + 0.55 * abs(dot(n, normalize(vec3(0.25, 0.45, 1.0)))); float far = near.w * smoothstep(5.0, 16.0, distance(place, near.xyz)); o = vec4(color.rgb * l, color.a * (1.0 - 0.8 * far)); }');
  var spot = program(
    'in vec3 a; uniform vec3 move; uniform mat4 view, lens; void main(){ gl_Position = lens * view * vec4(move + a * 0.0, 1.0); gl_PointSize = 26.0; }',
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
    parts.push({ vao: vao, count: c.count, kind: c.componentType, from: model.bufferViews[c.bufferView].byteOffset, move: n.translation, size: n.scale });
    for (var k = 0; k < 3; k++) { low[k] = Math.min(low[k], n.translation[k] - n.scale[k]); high[k] = Math.max(high[k], n.translation[k] + n.scale[k]); }
  });
  gl.bindVertexArray(null);
  gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ind);
  gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, body, gl.STATIC_DRAW);
  var whole = Math.max(1, Math.hypot(high[0] - low[0], high[1] - low[1], high[2] - low[2]) / 2);

  var camera = { x: 0, y: 0, z: 0, away: whole * 2.4, turn: -0.75, tilt: 0.55 }, row = null, point = null, rest = 0.12, asked = false, moving = 0;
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
    function draw3(p, r, g, b, alpha) {
      gl.uniform3fv(solid.move, p.move);
      gl.uniform3fv(solid.size, p.size);
      gl.uniform4f(solid.color, r, g, b, alpha);
      gl.bindVertexArray(p.vao);
      gl.drawElements(gl.TRIANGLES, p.count, p.kind, p.from);
    }
    var one = row && row.m[0] >= 0 ? parts[row.m[0]] : null, two = row && row.m[1] >= 0 ? parts[row.m[1]] : null;
    function pair3(alpha) {
      if (one) { draw3(one, 0.95, 0.17, 0.26, alpha); }
      if (two && two !== one) { draw3(two, 0.17, 0.82, 0.3, alpha); }
    }
    var grey = light ? 0.45 : 0.75, others = row ? rest : Math.max(rest, 0.35);
    var clear = others < 0.985;
    gl.disable(gl.BLEND);
    gl.depthMask(true);
    gl.depthFunc(gl.LEQUAL);
    if (!clear) { pair3(1); }
    if (others > 0.005) {
      // Far from the clash the rest is fainter still.
      if (point && clear) { gl.uniform4f(solid.near, point[0], point[1], point[2], 1); } else { gl.uniform4f(solid.near, 0, 0, 0, 0); }
      if (clear) { gl.enable(gl.BLEND); gl.depthMask(false); }
      parts.forEach(function (p) { if (p !== one && p !== two) { draw3(p, grey, grey, grey * 1.04, others); } });
    }
    gl.uniform4f(solid.near, 0, 0, 0, 0);
    // After the see-through rest, so that nothing dims the two.
    if (clear) { gl.disable(gl.BLEND); gl.depthMask(true); pair3(1); }
    // What one element hides of the other shines through a little.
    gl.enable(gl.BLEND);
    gl.depthMask(false);
    gl.depthFunc(gl.GREATER);
    pair3(0.28);
    if (point) {
      gl.disable(gl.DEPTH_TEST);
      gl.useProgram(spot.id);
      gl.uniformMatrix4fv(spot.view, false, view);
      gl.uniformMatrix4fv(spot.lens, false, lens);
      gl.uniform3fv(spot.move, point);
      gl.bindVertexArray(parts[0].vao);
      gl.drawArrays(gl.POINTS, 0, 1);
    }
    gl.depthMask(true);
    gl.bindVertexArray(null);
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
  function look(r) {
    row = r || null;
    point = r && r.at ? r.at : null;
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
  return { look: look, whole: all3, paint: ask, rest: function (v) { rest = v; ask(); }, count: parts.length };
}

$('model3d').hidden = !has3d;
$('model3d').addEventListener('click', function () { if ($('m3').hidden) { show3d(seen, $('model3d')); } else { hide3d(); } });
$('m_close').addEventListener('click', hide3d);
$('m_all').addEventListener('click', function () { if (scene) { scene.whole(); } });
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
