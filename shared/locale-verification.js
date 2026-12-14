(async function () {
  // Bounded snapshot loop. The launcher may call this repeatedly, but a single
  // call must stay well under the DevTools command budget, so it never runs long.
  var requested = __LOCALE_JSON__;
  var expectsChinese = /^zh/i.test(requested);
  var started = Date.now();
  var renderDeadline = 5000;
  var languageDeadline = 3000;
  var renderedAt = 0;
  var zhMarkers = ['新建任务', '新任务', '新聊天', '新建聊天', '定时任务', '拉取请求', '已安排', '插件', '技能', '自定义', '设置', '搜索', '文件', '编辑', '视图', '帮助', '常规', '应用语言'];
  var enMarkers = ['New task', 'New chat', 'Scheduled', 'Plugins', 'Skills', 'Customize', 'Settings', 'Search', 'File', 'Edit', 'View', 'Help', 'General', 'App language'];
  var result;
  do {
    var labels = [];
    document.querySelectorAll('button,a,[role="button"],[role="menuitem"],[role="tab"],[role="heading"],[role="combobox"],h1,h2,input[placeholder]').forEach(function (element) {
      if (!element.getClientRects().length || element.closest('[hidden],[aria-hidden="true"],[data-message-author-role],article')) return;
      [element.textContent, element.getAttribute('aria-label'), element.getAttribute('title'), element.getAttribute('placeholder')].forEach(function (label) {
        if (label) labels.push(label.trim().replace(/\s+/g, ' '));
      });
    });
    var matches = function (markers) { return markers.filter(function (marker) { return labels.indexOf(marker) >= 0; }).length; };
    var zhMatches = matches(zhMarkers), enMatches = matches(enMarkers);
    var documentLanguage = document.documentElement.lang || '';
    var languageMatches = expectsChinese ? /^zh/i.test(documentLanguage) : /^en/i.test(documentLanguage);
    var ownMarkers = expectsChinese ? zhMatches : enMatches;
    var otherMarkers = expectsChinese ? enMatches : zhMatches;
    var rendered = labels.length > 0;
    if (rendered && !renderedAt) renderedAt = Date.now();
    var ok = rendered && otherMarkers === 0 && (ownMarkers >= 2 || (languageMatches && ownMarkers >= 1));
    result = {
      status: ok ? 'ok' : (rendered ? 'partial' : 'pending'),
      requested: requested,
      documentLanguage: documentLanguage,
      languageMatches: languageMatches,
      zhMarkers: zhMatches,
      enMarkers: enMatches,
      ownMarkers: ownMarkers,
      otherMarkers: otherMarkers,
      controlsInspected: labels.length,
      rendered: rendered,
      elapsedMs: Date.now() - started,
      reason: ok ? '' : (rendered ? 'ui-language-not-confirmed' : 'ui-not-rendered')
    };
    if (ok) return JSON.stringify(result);
    // Blank window: keep waiting. Rendered but wrong language: allow a re-render.
    if (rendered && Date.now() - renderedAt >= languageDeadline) return JSON.stringify(result);
    if (Date.now() - started >= renderDeadline) return JSON.stringify(result);
    await new Promise(function (resolve) { window.setTimeout(resolve, 250); });
  } while (true);
})()
