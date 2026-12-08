import { spawn } from 'node:child_process';
import { readFile, writeFile, mkdir, rm } from 'node:fs/promises';
import { once } from 'node:events';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { Client } from './.mcp-sdk/node_modules/@modelcontextprotocol/sdk/dist/esm/client/index.js';
import { StreamableHTTPClientTransport } from './.mcp-sdk/node_modules/@modelcontextprotocol/sdk/dist/esm/client/streamableHttp.js';
import { StdioClientTransport } from './.mcp-sdk/node_modules/@modelcontextprotocol/sdk/dist/esm/client/stdio.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const unity = process.env.UNITY_EDITOR_PATH || 'D:/Program Files/Unity/2021.3.45f2/Editor';
const folder = path.join(root, 'Temp/OfflineMcp');
await mkdir(folder, { recursive: true });
const fixturePath = path.join(folder, `sdk-${process.pid}.json`);
const host = spawn(path.join(unity, 'Data/MonoBleedingEdge/bin/mono.exe'),
  [path.join(folder, 'McpRegression.exe'), '--serve', fixturePath], {
    cwd: root, windowsHide: true,
    env: { ...process.env, MONO_PATH: [
      folder, path.join(root, 'Build/GCEditor/GCEditor_Data/Managed'),
      path.join(unity, 'Data/Managed'), path.join(unity, 'Data/Managed/UnityEngine')
    ].join(';') }, stdio: ['ignore', 'pipe', 'pipe']
  });
let hostError = '';
host.stderr.on('data', b => { hostError += b; });
host.stdout.resume();
const exits = once(host, 'exit');
const clients = [];
let fixture, checks = 0;
function check(ok, label) {
  if (!ok) throw new Error(label);
  checks++;
  console.log(`PASS ${label}`);
}
async function call(client, name, args = {}, error = false) {
  const result = await client.callTool({ name, arguments: args });
  check(Boolean(result.isError) === error, `${name} ${error ? 'rejects invalid operation' : 'succeeds'}`);
  return result.structuredContent || JSON.parse(result.content[0].text);
}
async function guarded(client, name, args = {}, error = false) {
  const state = await call(client, 'editor_state');
  return call(client, name, { documentId: state.documentId, expectedRevision: state.revision, ...args }, error);
}
async function connectHttp() {
  const transport = new StreamableHTTPClientTransport(new URL(fixture.url), {
    requestInit: { headers: { Authorization: `Bearer ${fixture.token}` } }
  });
  const client = new Client({ name: 'gceditor-sdk-regression', version: '1.0.0' });
  clients.push({ client, transport });
  await client.connect(transport);
  return { client, transport };
}
async function raw(body, extra = {}, method = 'POST') {
  return fetch(fixture.url, {
    method, headers: { Authorization: `Bearer ${fixture.token}`, 'Content-Type': 'application/json', ...extra },
    ...(method === 'POST' ? { body: typeof body === 'string' ? body : JSON.stringify(body) } : {})
  });
}
try {
  for (let i = 0; i < 100; i++) {
    try { fixture = JSON.parse(await readFile(fixturePath, 'utf8')); break; } catch {}
    if (host.exitCode !== null) throw new Error(`Host exited: ${hostError}`);
    await new Promise(resolve => setTimeout(resolve, 100));
  }
  if (!fixture) throw new Error(`No host fixture: ${hostError}`);
  const { client: first, transport: firstTransport } = await connectHttp();
  const { client: second, transport: secondTransport } = await connectHttp();
  check(Boolean(firstTransport.sessionId) && firstTransport.sessionId !== secondTransport.sessionId,
    'official SDK initializes independent Streamable HTTP sessions');
  const list = await first.listTools();
  check(list.tools.length === 34, 'official SDK validates all 34 tool schemas');
  const preview = await first.callTool({ name: 'editor_screenshot', arguments: { width: 640 } });
  check(!preview.isError && preview.content[0].type === 'image' &&
    Buffer.from(preview.content[0].data, 'base64').subarray(0, 8).toString('hex') === '89504e470d0a1a0a',
    'HTTP returns PNG image content from offline protocol fixture');
  check(!preview.structuredContent.image && preview.structuredContent.mimeType === 'image/png',
    'screenshot structured metadata excludes duplicate base64 payload');
  const guide = await call(first, 'chart_guidelines');
  check(guide.text.includes('## 5. 交付验收') && guide.policy.includes('当前编辑器只支持一代原生格式'),
    'official HTTP client reads full guideline with format scope');
  check(!list.tools.some(t => t.name === 'gc_sky_keys'), 'non-native sky editing is not exposed');
  const parallel = await Promise.all([call(first, 'chart_info'), call(second, 'chart_info')]);
  check(parallel.every(i => i.noteCount === 1), 'concurrent clients with equal numeric RPC IDs remain isolated');
  const originalState = await call(first, 'editor_state');
  await guarded(first, 'gc_update_notes', { ids: [fixture.noteId], fields: {
    Type: 9, Color: [240, 100, 50, 255], Movement: { enabled: true, distance: 20 }
  } });
  let notes = await call(second, 'chart_query', { category: 'notes' });
  check(notes.items[0].type === 9 && notes.items[0].color[1] === 100 &&
    notes.items[0].movement.distance === 20, 'HTTP mutation is visible to a second client immediately');
  await call(first, 'gc_delete_notes', {
    documentId: originalState.documentId, expectedRevision: originalState.revision, ids: [fixture.noteId]
  }, true);
  await guarded(first, 'chart_apply', { operations: [
    { kind: 'update_notes', ids: [fixture.noteId], fields: { Type: 1 } },
    { kind: 'delete_notes', ids: ['invalid'] }
  ] }, true);
  notes = await call(first, 'chart_query', { category: 'notes' });
  check(notes.items[0].type === 9, 'failed HTTP batch leaves earlier operations unapplied');
  await guarded(first, 'editor_control', { action: 'undo' });
  notes = await call(second, 'chart_query', { category: 'notes' });
  check(notes.items[0].type === 1, 'HTTP mutation uses undo history');
  await guarded(first, 'editor_control', { action: 'redo' });
  await guarded(first, 'gc_update_notes', { ids: [fixture.noteId], fields: {
    Movement: { yawDeg: 90, pitchDeg: 30 }
  } });
  notes = await call(second, 'chart_query', { category: 'notes' });
  check(Math.abs(notes.items[0].yaw - 90) < 0.0001 && Math.abs(notes.items[0].pitch - 30) < 0.0001,
    'HTTP movement edits are baked into native world yaw and pitch');
  await guarded(first, 'gc_update_notes', { ids: [fixture.noteId], fields: {
    Movement: { railSide: 'outer', railOffsetDeg: 45 }
  } });
  notes = await call(second, 'chart_query', { category: 'notes' });
  check(Number.isFinite(notes.items[0].yaw) && Number.isFinite(notes.items[0].pitch) &&
    notes.items[0].movement.distance === 20, 'rail side and angular offset work through real MCP client');
  await guarded(first, 'gc_update_notes', { ids: [fixture.noteId], fields: {
    Type: 3, Duration: 1, Movement: { enabled: true }
  } }, true);
  notes = await call(second, 'chart_query', { category: 'notes' });
  check(notes.items[0].type === 9, 'rejected sustained movement preserves the live note');
  await guarded(first, 'gc_camera_keys', { keys: [{ timeMs: 2000, roll: 20 }] }, true);
  await guarded(first, 'editor_control', { action: 'recording', enabled: true });
  await guarded(first, 'chart_apply', { operations: [
    { kind: 'add_models', models: [{ model: 'Cube', position: [1, 2, 3] }] },
    { kind: 'model_keys', indices: [0], channel: 'position', keys: [{ timeMs: 1000, value: [2, 3, 4], blend: 1 }] },
    { kind: 'camera_keys', keys: [{ timeMs: 2000, roll: 20 }] },
    { kind: 'sky_colors', keys: [{ timeMs: 0, layout: 'solid', colors: [[255, 0, 0, 255]], interpolate: true },
      { timeMs: 2000, layout: 'columns', colors: [[0, 0, 255, 255], [0, 255, 0, 255], [255, 0, 0, 255]] }] }
  ] });
  const models = await call(first, 'chart_query', { category: 'models' });
  check(models.items[0].keys.position[0].value[1] === 3, 'native model animation edited through MCP');
  await guarded(first, 'gc_generate_rail', {
    shape: 'helix', startMs: 18729, endMs: 19890, turns: 3, radiusX: 8
  });
  const rail = await call(first, 'chart_query', { category: 'rail', startMs: 18729, endMs: 19891, limit: 200 });
  check(rail.total > 100 && rail.items[0].timeMs === 18729, 'requested endpoint helix created using existing native rail records');
  await guarded(first, 'gc_rail_curve', {
    startMs: 18729, endMs: 19890, function: 'wave', amplitude: 3, cycles: 2,
    secondaryAmplitude: 1, harmonic: 3, planeDeg: 30, segments: 64, uniform: true
  });
  const wave = await call(first, 'chart_query', { category: 'rail', startMs: 18729, endMs: 19891 });
  check(wave.total === 65 && wave.items[0].timeMs === 18729 && wave.items.at(-1).timeMs === 19890,
    'rich curve parameters work through official MCP client and retain requested anchors');
  const savePath = path.join(folder, `sdk-chart-${process.pid}.gcedit`);
  const exportPath = path.join(folder, `sdk-chart-${process.pid}.bytes`);
  await guarded(first, 'chart_save', { path: savePath });
  const exported = await guarded(first, 'chart_export', { path: exportPath });
  check((await readFile(savePath)).length > 0 && (await readFile(exported.path)).length > 0 &&
    (await readFile(exported.clipPath)).length >= 8 && (await readFile(exported.extPath)).length > 0,
    'HTTP saves real workspace and native chart files');
  await guarded(first, 'chart_save', { path: savePath }, true);
  await guarded(first, 'chart_open', { path: savePath });
  const reopened = await call(first, 'editor_state');
  check(reopened.documentId !== originalState.documentId, 'opening chart invalidates previous document session');
  const stdioTransport = new StdioClientTransport({
    command: path.join(root, 'Assets/StreamingAssets/Mcp/gceditor-mcp.exe'),
    args: ['--url', fixture.url], env: { ...process.env, GCEDITOR_MCP_TOKEN: fixture.token }, stderr: 'pipe'
  });
  const stdio = new Client({ name: 'gceditor-stdio-regression', version: '1.0.0' });
  clients.push({ client: stdio, transport: stdioTransport });
  await stdio.connect(stdioTransport);
  check((await stdio.listTools()).tools.length === 34, 'official SDK initializes bundled standalone STDIO bridge');
  const stdioPreview = await stdio.callTool({ name: 'editor_screenshot', arguments: { height: 640 } });
  check(!stdioPreview.isError && stdioPreview.content.some(c => c.type === 'image' && c.mimeType === 'image/png'),
    'STDIO forwards screenshot image content from offline fixture');
  const stdioGuide = await call(stdio, 'chart_guidelines');
  check(stdioGuide.text === guide.text, 'STDIO and HTTP return identical bundled guideline text');
  await guarded(stdio, 'gc_update_notes', { ids: [fixture.noteId], fields: { Color: [10, 20, 30, 255] } });
  notes = await call(first, 'chart_query', { category: 'notes', ids: [fixture.noteId] });
  check(notes.items[0].color[0] === 10, 'STDIO and HTTP edit the same live document');
  const modelPath = path.join(folder, `sdk-model-${process.pid}.obj`);
  await writeFile(modelPath, 'v 0 0 0\nv 2 0 0\nv 0 2 0\nf 1 2 3\n');
  const asset = await guarded(stdio, 'scene_assets', { action: 'import_model', path: modelPath,
    fields: { position: [10, 20, 30], rotation: [0, 45, 0], boneRotation: [1, 2, 3] } });
  const catalog = await call(first, 'scene_catalog', { search: asset.model });
  check(catalog.total === 1 && catalog.items[0].modelIndices[0] === asset.addedIndices[0],
    'STDIO imports a real OBJ and HTTP sees the same model catalog and scene instance');
  await guarded(first, 'editor_control', { action: 'recording', enabled: true });
  await guarded(first, 'gc_model_keys', { indices: asset.addedIndices, channel: 'position',
    keys: [{ timeMs: 0, value: [0, 0, 0], loop: true }, { timeMs: 2000, value: [0, 20, 0] }] });
  const duplicate = await guarded(stdio, 'scene_assets', { action: 'duplicate_models',
    indices: asset.addedIndices, offset: [15, 0, 0] });
  const target = duplicate.mapping[0].index;
  await guarded(first, 'scene_assets', { action: 'copy_animation', sourceIndex: asset.addedIndices[0],
    indices: [target], offsetMs: 500, replace: true });
  let scene = await call(first, 'chart_query', { category: 'models' });
  check(scene.items[target].position[0] === 25 && scene.items[target].keys.position[0].timeMs === 500 &&
    scene.items[target].keys.position[0].loop && scene.items[target].boneRotation[2] === 3,
    'mixed transports duplicate placement, bones and animation including native loop flags');
  await guarded(first, 'scene_assets', { action: 'convert_models', indices: [target], structural: true });
  scene = await call(stdio, 'chart_query', { category: 'models' });
  check(scene.items[target].wireframe && scene.items[target].keys.position[0].timeMs === 500,
    'model framework conversion preserves animation time over real MCP');
  await guarded(stdio, 'scene_assets', { action: 'scene_names', sceneAction: 'add', name: 'SDK scene' });
  await guarded(first, 'gc_edit_models', { indices: [target], fields: { scene: 'SDK scene' } });
  await guarded(first, 'scene_assets', { action: 'scene_names', sceneAction: 'rename', sceneIndex: 0, name: 'SDK renamed' });
  scene = await call(first, 'chart_query', { category: 'models' });
  check(scene.items[target].scene === 'SDK renamed', 'scene naming and native object assignment stay synchronized');
  await rm(modelPath, { force: true });
  await guarded(first, 'chart_new', { settings: { title: 'SDK new', bpm: 150, lengthSeconds: 180,
    audioOffsetMs: 750, railSpeed: 3 }, discardUnsaved: true });
  let info = await call(second, 'chart_info');
  check(info.title === 'SDK new' && info.tempos[0].bpm === 150 && info.audioOffsetMs === 750 &&
    info.noteCount === 0 && info.state.dirty, 'HTTP creates a configured unsaved chart visible to other clients');
  await guarded(first, 'chart_new', {}, true);
  await guarded(first, 'gc_tempo_keys', { keys: [{ timeMs: 0, bpm: 180 }, { timeMs: 2000, bpm: 120 }],
    retimeRailBeats: false });
  await guarded(first, 'gc_chart_settings', { fields: { Title: 'SDK parameters', AudioOffset: 300,
    BeatGridOffset: 250, DefaultNoteAppear: 8 }, style: { visibleBeats: 8 } });
  info = await call(second, 'chart_info');
  check(info.title === 'SDK parameters' && info.tempos.length === 2 && info.tempos[0].bpm === 180 &&
    info.beatGridOffsetMs === 250 && info.audioOffsetMs === 300, 'HTTP edits BPM events and chart parameters');
  const osuPath = path.join(folder, `sdk-${process.pid}.osu`);
  await writeFile(osuPath, 'osu file format v14\n[General]\nMode:3\nAudioLeadIn:750\n' +
    '[Metadata]\nTitle:SDK osu\nVersion:4K\n[Difficulty]\nCircleSize:4\n' +
    '[TimingPoints]\n250,500,4,2,1,80,1,0\n1500,400,4,2,1,80,1,0\n' +
    '[HitObjects]\n64,192,1000,1,0,0:0:0:0:\n192,192,1250,128,0,2250:0:0:0:0:\n');
  await guarded(stdio, 'chart_import_osu', { path: osuPath, silentEditing: true, discardUnsaved: true });
  info = await call(first, 'chart_info');
  check(info.noteCount === 2 && info.audioOffsetMs === 750 && info.beatGridOffsetMs === 1000 &&
    info.tempos.at(-1).timeMs === 2250, 'STDIO imports osu with lead-in and tempo offsets visible over HTTP');
  notes = await call(first, 'chart_query', { category: 'notes' });
  check(notes.items[0].timeMs === 1750 && notes.items[1].type === 3, 'osu notes and holds retain shifted native timing');
  await rm(osuPath, { force: true });
  let response = await raw({ jsonrpc: '2.0', id: 1, method: 'ping' }, { Authorization: 'Bearer invalid' });
  check(response.status === 401, 'unauthorized request rejected');
  response = await raw({ jsonrpc: '2.0', id: 1, method: 'ping' }, { Origin: 'https://foreign.example' });
  check(response.status === 403, 'foreign Origin rejected');
  response = await raw('{invalid');
  check(response.status === 400 && (await response.json()).error.code === -32700, 'malformed JSON returns protocol parse error');
  response = await raw({ jsonrpc: {}, id: 1, method: 'ping' });
  check(response.status === 400 && (await response.json()).error.code === -32600, 'malformed envelope returns protocol error');
  response = await raw({ jsonrpc: '2.0', id: 1, method: 'ping' });
  check(response.status === 404, 'requests without initialized session rejected');
  response = await raw({ jsonrpc: '2.0', id: 1, method: 'ping' }, {
    'Mcp-Session-Id': firstTransport.sessionId, 'MCP-Protocol-Version': 'invalid'
  });
  check(response.status === 400, 'unsupported negotiated protocol rejected');
  response = await raw({ jsonrpc: '2.0', id: 1, method: 'unknown' }, { 'Mcp-Session-Id': firstTransport.sessionId });
  check((await response.json()).error.code === -32601, 'unknown method returns method-not-found');
  response = await raw({ jsonrpc: '2.0', id: 1, method: 'tools/call', params: { name: 'missing' } },
    { 'Mcp-Session-Id': firstTransport.sessionId });
  check((await response.json()).error.code === -32602, 'unknown tool returns invalid-params');
  await secondTransport.terminateSession();
  check(!secondTransport.sessionId, 'official SDK terminates HTTP session cleanly');
  console.log(`SUMMARY SDK checks=${checks} failures=0`);
} finally {
  for (const { client, transport } of clients.reverse()) {
    try {
      if (transport instanceof StreamableHTTPClientTransport && transport.sessionId) await transport.terminateSession();
      await client.close();
    } catch {}
  }
  if (fixture) await writeFile(fixture.stopPath, '');
  const timeout = setTimeout(() => host.kill(), 5000);
  try { await exits; } finally { clearTimeout(timeout); }
  if (hostError) console.error(hostError);
  await rm(fixturePath, { force: true });
  await rm(`${fixturePath}.stop`, { force: true });
}
