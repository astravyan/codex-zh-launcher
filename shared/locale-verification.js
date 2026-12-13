(async function () {
  var requested = __LOCALE_JSON__;
  var expectsChinese = /^zh/i.test(requested);
  var started = Date.now();
  var zhMarkers = ['新建任务', '新任务', '新聊天', '新建聊天', '定时任务', '拉取请求', '已安排', '插件', '技能', '自定义', '设置', '搜索', '文件', '编辑', '视图', '帮助', '常规', '应用语言'];
  var enMarkers = ['New task', 'New chat', 'Scheduled', 'Plugins', 'Skills', 'Customize', 'Settings', 'Search', 'File', 'Edit', 'View', 'Help', 'General', 'App language'];
  var result;
  do {
    // Inspect application controls, never arbitrary chat/message text.
    var labels = [];
    document.querySelectorAll('button,a,[role="button"],[role="menuitem"],[role="tab"],[role="heading"],[role="combobox"],h1,h2,input[placeholder]').forEach(function (element) {
      if (!element.closest('[hidden],[aria-hidden="true"],[data-message-author-role],article')) {
        [element.textContent, element.getAttribute('aria-label'), element.getAttribute('title'), element.getAttribute('placeholder')].forEach(function (label) {
          if (label) labels.push(label.trim().replace(/\s+/g, ' '));
        });
      }
    });
    var visibleText = document.body && document.body.innerText ? document.body.innerText.trim() : '';
    var matches = function (markers) { return markers.filter(function (marker) { return labels.indexOf(marker) >= 0; }); };
    var zhMatched = matches(zhMarkers), enMatched = matches(enMarkers);
    var documentLanguage = document.documentElement.lang || '';
    var languageMatches = expectsChinese ? /^zh/i.test(documentLanguage) : /^en/i.test(documentLanguage);
    var ownMatched = expectsChinese ? zhMatched : enMatched;
    var otherMatched = expectsChinese ? enMatched : zhMatched;
    var ownMarkers = ownMatched.length, otherMarkers = otherMatched.length;
    // 双倍优势时允许对方标记少量混杂；否则要求己方命中且对方为零。
    var ok = ownMarkers >= 2 ? ownMarkers > otherMarkers * 2 : (ownMarkers >= 1 && otherMarkers === 0);
    // 是否真的渲染出界面（窗口隐藏时 innerText 与控件尺寸都可能为空）。
    var rendered = labels.length > 0 || visibleText.length > 0;
    result = {
      status: ok ? 'ok' : 'partial',
      requested: requested,
      documentLanguage: documentLanguage,
      languageMatches: languageMatches,
      zhMarkers: zhMarkers.length ? zhMatched.length : 0,
      enMarkers: enMatched.length,
      ownMatched: ownMatched,
      otherMatched: otherMatched,
      rendered: rendered,
      controlsInspected: labels.length,
      visibleTextLength: visibleText.length,
      reason: ok ? '' : (rendered ? 'ui-language-not-confirmed' : 'ui-not-rendered')
    };
    if (ok || Date.now() - started >= 10000) return JSON.stringify(result);
    await new Promise(function (resolve) { window.setTimeout(resolve, 250); });
  } while (true);
})()
