(function () {
  // Codex only loads its bundled Chinese resources when the Statsig dynamic config
  // 72216192 reports enable_i18n=true. Behind an international proxy that value can
  // come back false (region gating) or be missing entirely, which leaves the UI in
  // English while <html lang> still says zh-CN. This script wraps the running
  // Statsig client inside the renderer so the gate always reads true. It never
  // touches Codex files, and it fails quietly: a missing client only means the
  // launcher reports a partial result instead of claiming success.
  var configId = '72216192';
  var gate = (typeof __CODEX_ZH_GATE__ === 'undefined') ? true : !!__CODEX_ZH_GATE__;
  var state = globalThis.__codexZhI18nState || {
    configId: configId,
    gate: gate,
    patchedClients: 0,
    patchedConfigs: 0,
    forcedReads: 0,
    observedEnableI18n: null,
    lastPatchAt: 0
  };
  state.configId = configId;
  state.gate = gate;
  try { globalThis.__codexZhI18nState = state; } catch (_) {}

  function readObserved(config) {
    if (!config || typeof config.get !== 'function') return undefined;
    try { return config.get('enable_i18n', undefined); } catch (_) { return undefined; }
  }

  function configLike(name, value, reason) {
    return {
      name: name,
      ruleID: '',
      idType: null,
      details: { reason: reason },
      value: value,
      get: function (key, fallback) {
        if (Object.prototype.hasOwnProperty.call(value, key)) return value[key];
        return fallback;
      }
    };
  }

  function forcedConfig(name) {
    return configLike(name, { enable_i18n: true, locale_source: 'SYSTEM' }, 'CodexZhLauncher');
  }

  // Baseline used only by the launcher's --simulate-english self test: it shows the
  // pre-fix behaviour (English UI) so the fixed run can be compared against it.
  function deniedConfig(name) {
    return configLike(name, { enable_i18n: false, locale_source: 'SYSTEM' }, 'CodexZhLauncherSimulated');
  }

  function pick(name) {
    return gate ? forcedConfig(name) : deniedConfig(name);
  }

  // The Statsig constructor assigns the memoized getters *after* it registers the
  // instance, so a single wrap can be overwritten. Keep the original once and
  // re-assert the wrapper on every pass until it sticks.
  function wrap(client) {
    if (!client || (typeof client !== 'object' && typeof client !== 'function')) return client;
    try {
      var originalDynamic = client.__codexZhOriginalDynamic;
      if (typeof originalDynamic !== 'function') {
        originalDynamic = client.getDynamicConfig;
        if (typeof originalDynamic === 'function') {
          Object.defineProperty(client, '__codexZhOriginalDynamic', { value: originalDynamic, configurable: true });
        }
      }
      if (typeof originalDynamic === 'function') {
        var patchedDynamic = function (name) {
          var real = originalDynamic.apply(this, arguments);
          if (String(name) !== configId) return real;
          var observed = readObserved(real);
          if (typeof observed !== 'undefined') state.observedEnableI18n = observed;
          state.forcedReads += 1;
          state.lastPatchAt = Date.now();
          return pick(String(name));
        };
        if (client.getDynamicConfig !== patchedDynamic) {
          Object.defineProperty(client, 'getDynamicConfig', {
            configurable: true,
            writable: true,
            value: patchedDynamic
          });
        }
      }

      var originalLayer = client.__codexZhOriginalLayer;
      if (typeof originalLayer !== 'function') {
        originalLayer = client.getLayer;
        if (typeof originalLayer === 'function') {
          Object.defineProperty(client, '__codexZhOriginalLayer', { value: originalLayer, configurable: true });
        }
      }
      if (typeof originalLayer === 'function') {
        var patchedLayer = function (name) {
          var real = originalLayer.apply(this, arguments);
          if (String(name) !== configId) return real;
          return pick(String(name));
        };
        if (client.getLayer !== patchedLayer) {
          Object.defineProperty(client, 'getLayer', {
            configurable: true,
            writable: true,
            value: patchedLayer
          });
        }
      }

      Object.defineProperty(client, '__codexZhWrapped', { value: true, configurable: true });
      if (!client.__codexZhPatchedOnce) {
        Object.defineProperty(client, '__codexZhPatchedOnce', { value: true, configurable: true });
        state.patchedClients += 1;
        // Compatibility alias: the macOS build still reads patchedConfigs.
        state.patchedConfigs = (state.patchedConfigs || 0) + 1;
      }
      state.lastPatchAt = Date.now();
    } catch (_) {}
    return client;
  }

  // The Statsig client registers itself in window.__STATSIG__ while Codex boots.
  // Intercepting that registration is what makes the gate true on the very first
  // render, without waiting for a network response or a page reload.
  function ensureStatsigHook() {
    var scope = globalThis;
    var existing = null;
    try { existing = scope.__STATSIG__; } catch (_) {}
    if (existing && existing.__codexZhHook) return existing;
    var base = (existing && typeof existing === 'object') ? existing : {};
    var firstInstance = base.firstInstance || null;
    var source = (base.instances && typeof base.instances === 'object') ? base.instances : {};
    var instances = new Proxy(source, {
      set: function (target, key, value) {
        target[key] = wrap(value);
        // The constructor finishes right after registering the instance and may
        // reassign its getters, so re-assert once the current task is done.
        try { Promise.resolve().then(function () { wrap(value); }); } catch (_) {}
        return true;
      }
    });
    try { base.instances = instances; } catch (_) {}
    try {
      Object.defineProperty(base, 'firstInstance', {
        configurable: true,
        get: function () { return firstInstance; },
        set: function (value) { firstInstance = wrap(value); }
      });
    } catch (_) {
      try { base.firstInstance = wrap(base.firstInstance); } catch (_) {}
    }
    if (typeof base.instance !== 'function') {
      base.instance = function (key) {
        if (key) return instances[key];
        return firstInstance;
      };
    }
    try { Object.defineProperty(base, '__codexZhHook', { value: true, configurable: true }); } catch (_) {}
    try { scope.__STATSIG__ = base; } catch (_) {}
    if (firstInstance) wrap(firstInstance);
    return base;
  }

  function collectClients() {
    var list = [];
    var scope = null;
    try { scope = globalThis.__STATSIG__; } catch (_) {}
    if (!scope) return list;
    var push = function (client) {
      if (!client || (typeof client !== 'object' && typeof client !== 'function')) return;
      if (list.indexOf(client) >= 0) return;
      list.push(client);
    };
    try { push(scope.firstInstance); } catch (_) {}
    try {
      var instances = scope.instances;
      if (instances && typeof instances === 'object') {
        Object.keys(instances).forEach(function (key) { push(instances[key]); });
      }
    } catch (_) {}
    return list;
  }

  // Codex re-renders its locale provider on the Statsig "values_updated" event, so a
  // running session can be repaired without a reload.
  function announce(client) {
    try {
      var status = client.loadingStatus || 'Ready';
      if (typeof client.$emt === 'function') client.$emt({ name: 'values_updated', status: status });
      else if (typeof client.emit === 'function') client.emit('values_updated', { status: status });
    } catch (_) {}
  }

  function applyNow() {
    var clients = collectClients();
    for (var i = 0; i < clients.length; i++) wrap(clients[i]);
    for (var j = 0; j < clients.length; j++) announce(clients[j]);
    return clients.length;
  }

  var hook = null;
  try { hook = ensureStatsigHook(); } catch (_) {}
  var liveClients = 0;
  try { liveClients = applyNow(); } catch (_) {}

  // Late registrations and late subscribers: repeat the wrap and the re-render
  // notification for a few seconds, then stop.
  var ticks = 8;
  var timer = window.setInterval(function () {
    try { applyNow(); } catch (_) {}
    ticks -= 1;
    if (ticks <= 0) window.clearInterval(timer);
  }, 250);

  try {
    Object.defineProperty(Navigator.prototype, 'language', {
      configurable: true,
      get: function () { return 'zh-CN'; }
    });
    Object.defineProperty(Navigator.prototype, 'languages', {
      configurable: true,
      get: function () { return ['zh-CN', 'zh']; }
    });
  } catch (_) {}

  return JSON.stringify({
    status: state.patchedClients > 0 && state.patchedConfigs > 0 ? 'ok' : 'pending',
    configId: configId,
    gate: gate,
    enable_i18n: gate,
    locale_source: 'SYSTEM',
    patchedClients: state.patchedClients,
    patchedConfigs: state.patchedClients,
    forcedReads: state.forcedReads,
    observedEnableI18n: (typeof state.observedEnableI18n === 'undefined') ? null : state.observedEnableI18n,
    liveClients: liveClients,
    hookedGlobal: !!hook,
    lastPatchAt: state.lastPatchAt
  });
})()
