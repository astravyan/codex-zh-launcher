// Zero-dependency gate test: no Codex process, no browser, no network.
// Mirrors the Codex Statsig client shape: get(key, fallback) only falls back when
// the key is absent, so a server value of false is not rescued by defaults.
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const assert = require('node:assert/strict');

const source = fs.readFileSync(path.join(__dirname, '../shared/i18n-bootstrap.js'), 'utf8');

function makeClient(realValue) {
  const config = name => ({
    name,
    value: { enable_i18n: realValue },
    get(key, fallback) { return Object.prototype.hasOwnProperty.call(this.value, key) ? this.value[key] : fallback; }
  });
  return {
    loadingStatus: 'Ready',
    emitted: 0,
    lastPayload: null,
    $emt(payload) { this.emitted += 1; this.lastPayload = payload; },
    getDynamicConfig(name) { return config(name); },
    getLayer(name) { return config(name); }
  };
}

function run(gate, seed) {
  const sandbox = { console, setInterval: () => 0, clearInterval: () => {}, setTimeout: () => 0 };
  sandbox.window = sandbox;
  sandbox.globalThis = sandbox;
  if (seed) sandbox.__STATSIG__ = seed;
  vm.createContext(sandbox);
  vm.runInContext('var __CODEX_ZH_GATE__ = ' + gate + ';\n' + source, sandbox);
  return sandbox;
}

let passed = 0;
const check = (ok, name) => { assert.ok(ok, name); console.log('PASS ' + name); passed++; };
const exists = sandbox => !!sandbox.__STATSIG__ && typeof sandbox.__STATSIG__ === 'object';

// 1. Fresh document: registration is intercepted before the first render.
{
  const box = run(true);
  check(exists(box) && box.__STATSIG__.instances, 'statsig_global_prepared_before_boot');
  const client = makeClient(false);
  box.__STATSIG__.instances['sdk-key'] = client;
  const gate = client.getDynamicConfig('72216192').get('enable_i18n', false);
  check(gate === true, 'gate_forced_true_when_server_value_is_false');
  check(client.getDynamicConfig('other').get('enable_i18n', false) === false, 'other_dynamic_config_untouched');
  check(client.getLayer('72216192').get('locale_source', 'IDE') === 'SYSTEM', 'locale_source_forced_system');
  check(box.__codexZhI18nState.observedEnableI18n === false, 'observed_server_value_recorded');
  check(box.__codexZhI18nState.patchedClients === 1, 'client_patched_once');
  box.__STATSIG__.instances['sdk-key'] = client;
  check(box.__codexZhI18nState.patchedClients === 1, 'repatching_same_client_is_idempotent');
}

// 2. Missing config (proxy blocks the endpoint): fallback path must still be true.
{
  const box = run(true);
  const client = {
    loadingStatus: 'Ready',
    $emt() {},
    getDynamicConfig(name) { return { name, value: {}, get(key, fallback) { return fallback; } }; }
  };
  box.__STATSIG__.instances.k = client;
  check(client.getDynamicConfig('72216192').get('enable_i18n', false) === true, 'gate_forced_when_config_missing');
}

// 3. Live session: an already registered client is patched and told to re-render.
{
  const client = makeClient(false);
  const box = run(true, { instances: { k: client }, firstInstance: client });
  check(box.__codexZhI18nState.patchedClients >= 1, 'existing_client_patched');
  check(client.getDynamicConfig('72216192').get('enable_i18n', false) === true, 'existing_client_gate_forced');
  check(client.emitted >= 1 && client.lastPayload && client.lastPayload.name === 'values_updated',
    'values_updated_emitted_for_rerender');
  check(box.__STATSIG__.firstInstance === client, 'first_instance_identity_preserved');
}

// 4. Baseline mode reproduces the unfixed state so A/B runs are comparable.
{
  const box = run(false);
  box.__STATSIG__.firstInstance = makeClient(true);
  check(box.__STATSIG__.firstInstance.getDynamicConfig('72216192').get('enable_i18n', true) === false,
    'simulated_english_mode_reproduces_failure');
}

// 5. Repeat execution (launch path installs the script twice) stays safe.
{
  const box = run(true);
  const client = makeClient(false);
  box.__STATSIG__.instances.k = client;
  vm.runInContext('var __CODEX_ZH_GATE__ = true;\n' + source, box);
  check(box.__codexZhI18nState.patchedClients >= 1, 'second_install_keeps_working');
  check(client.getDynamicConfig('72216192').get('enable_i18n', false) === true,
    'second_install_still_forces_gate');
  check(box.__codexZhI18nState.forcedReads >= 1, 'second_install_counts_reads');
}

// 6. The Statsig constructor assigns its memoized getters after registration; the
//    wrapper must be re-asserted instead of being silently replaced.
{
  const box = run(true);
  const client = makeClient(false);
  box.__STATSIG__.instances.k = client;
  client.getDynamicConfig = function (name) {
    return { name, value: {}, get(key, fallback) { return fallback; } };
  };
  check(client.getDynamicConfig('72216192').get('enable_i18n', false) === false,
    'constructor_overwrite_reproduces_regression');
  vm.runInContext('var __CODEX_ZH_GATE__ = true;\n' + source, box);
  check(client.getDynamicConfig('72216192').get('enable_i18n', false) === true,
    'gate_wrapper_reasserted_after_overwrite');
  check(box.__codexZhI18nState.patchedClients === 1, 'reassert_does_not_inflate_client_count');
}

console.log('i18n-gate tests passed: ' + passed);

