(function () {
  'use strict';

  var state = {
    messages: [],
    requests: [],
    platform: '',
    selectedId: null,
    search: '',
    view: 'preview',
    knownIds: new Set(),
    newIds: new Set(),
    detailRequest: null,
    detailRequestLoading: false,
    detailSignature: '',
    loading: false,
    connected: true
  };

  var el = {};
  var toastTimer = null;
  var pollTimer = null;

  document.addEventListener('DOMContentLoaded', function () {
    cacheElements();
    bindEvents();
    poll();
    pollTimer = setInterval(poll, 2000);
  });

  function cacheElements() {
    el.tabs = document.getElementById('platformTabs');
    el.list = document.getElementById('messageList');
    el.listEmpty = document.getElementById('listEmpty');
    el.search = document.getElementById('searchInput');
    el.stats = document.getElementById('statsBar');
    el.serverState = document.getElementById('serverState');

    el.placeholder = document.getElementById('detailPlaceholder');
    el.detail = document.getElementById('detailContent');
    el.dProvider = document.getElementById('dProvider');
    el.dAction = document.getElementById('dAction');
    el.dTitle = document.getElementById('dTitle');
    el.dMeta = document.getElementById('dMeta');

    el.viewTabs = Array.prototype.slice.call(document.querySelectorAll('.preview-tabs button'));
    el.viewPreview = document.getElementById('viewPreview');
    el.viewRaw = document.getElementById('viewRaw');
    el.viewPayload = document.getElementById('viewPayload');
    el.viewResponse = document.getElementById('viewResponse');

    el.helpModal = document.getElementById('helpModal');
    el.toast = document.getElementById('toast');
    el.countAll = document.getElementById('countAll');
    el.countSubmail = document.getElementById('countSubmail');
    el.countAliyun = document.getElementById('countAliyun');
  }

  function bindEvents() {
    el.tabs.addEventListener('click', function (event) {
      var button = event.target.closest('button[data-platform]');
      if (!button) return;
      state.platform = button.dataset.platform || '';
      el.tabs.querySelectorAll('button').forEach(function (b) {
        b.classList.toggle('active', b === button);
      });
      renderList(true);
    });

    el.list.addEventListener('click', function (event) {
      var item = event.target.closest('[data-id]');
      if (!item) return;
      selectMessage(item.dataset.id);
    });

    el.search.addEventListener('input', function () {
      state.search = el.search.value.trim().toLowerCase();
      renderList(true);
    });

    document.getElementById('btnRefresh').addEventListener('click', function () {
      loadData(false);
    });

    document.getElementById('btnExport').addEventListener('click', exportMessages);

    document.getElementById('btnClear').addEventListener('click', async function () {
      if (!confirm('确定清空所有短信和请求记录？')) return;
      try {
        await fetch('/__admin/reset', { method: 'POST' });
        state.messages = [];
        state.requests = [];
        state.selectedId = null;
        state.knownIds = new Set();
        state.newIds = new Set();
        state.detailRequest = null;
        state.detailSignature = '';
        renderAll(true);
        showToast('已清空');
      } catch (e) {
        showToast('清空失败：' + e.message);
      }
    });

    el.viewTabs.forEach(function (tab) {
      tab.addEventListener('click', function () {
        setView(tab.dataset.view);
      });
    });

    document.getElementById('btnCopyJson').addEventListener('click', copySelectedJson);
    document.getElementById('btnDelete').addEventListener('click', deleteSelected);

    document.getElementById('btnHelp').addEventListener('click', function () {
      openModal(el.helpModal);
    });

    bindModalClose(el.helpModal);

    document.addEventListener('keydown', function (event) {
      if (event.key === 'Escape') {
        closeModal(el.helpModal);
      }
    });
  }

  function bindModalClose(modal) {
    modal.addEventListener('click', function (event) {
      if (event.target === modal) closeModal(modal);
    });
    modal.querySelectorAll('[data-close]').forEach(function (button) {
      button.addEventListener('click', function () { closeModal(modal); });
    });
  }

  function openModal(modal) {
    modal.classList.remove('hidden');
    document.body.classList.add('modal-open');
  }

  function closeModal(modal) {
    modal.classList.add('hidden');
    if (document.querySelectorAll('.modal-backdrop:not(.hidden)').length === 0) {
      document.body.classList.remove('modal-open');
    }
  }

  async function fetchJson(url, options) {
    var response = await fetch(url, options);
    if (!response.ok) {
      var text = await response.text();
      throw new Error(text || ('HTTP ' + response.status));
    }
    return response.json();
  }

  async function poll() {
    if (state.loading) return;
    state.loading = true;
    try {
      await loadData(true);
    } finally {
      state.loading = false;
    }
  }

  async function loadData(silent) {
    try {
      var results = await Promise.all([
        fetchJson('/__admin/messages?take=500'),
        fetchJson('/__admin/requests?take=500')
      ]);

      var incoming = results[0] || [];
      var requests = results[1] || [];
      var previousIds = state.knownIds;

      if (previousIds.size > 0) {
        var newOnes = incoming.filter(function (m) { return !previousIds.has(m.messageId); });
        if (newOnes.length > 0) {
          state.newIds = new Set(newOnes.map(function (m) { return m.messageId; }));
          setTimeout(function () { state.newIds = new Set(); }, 1600);
        }
      }

      state.knownIds = new Set(incoming.map(function (m) { return m.messageId; }));
      state.messages = incoming;
      state.requests = requests;

      if (state.selectedId && !incoming.some(function (m) { return m.messageId === state.selectedId; })) {
        state.selectedId = null;
      }

      if (!state.selectedId && incoming.length > 0) {
        state.selectedId = incoming[0].messageId;
        ensureRequestDetail();
      }

      setConnected(true);
      renderAll(false);
    } catch (e) {
      setConnected(false);
      if (!silent) {
        showToast('加载失败：' + e.message);
      }
    }
  }

  function setConnected(connected) {
    state.connected = connected;
    el.serverState.classList.toggle('offline', !connected);
    el.serverState.innerHTML = '<i></i>' + (connected ? '已连接' : '连接断开');
  }

  function renderAll(force) {
    renderCounts();
    renderList(force);
    renderStats();
    renderDetail(force);
  }

  function renderCounts() {
    var submail = 0;
    var aliyun = 0;
    state.messages.forEach(function (m) {
      if (m.provider === 'submail') submail++;
      if (m.provider === 'aliyun') aliyun++;
    });
    el.countAll.textContent = state.messages.length;
    el.countSubmail.textContent = submail;
    el.countAliyun.textContent = aliyun;
  }

  function filteredMessages() {
    return state.messages.filter(function (m) {
      if (state.platform && m.provider !== state.platform) return false;
      if (!state.search) return true;
      var haystack = [
        m.recipient,
        m.content,
        m.templateCode,
        m.templateParam,
        m.signName,
        m.messageId,
        m.appId,
        m.tag,
        m.project
      ].filter(Boolean).join('\n').toLowerCase();
      return haystack.indexOf(state.search) >= 0;
    });
  }

  function renderList(force) {
    var visible = filteredMessages();
    el.listEmpty.classList.toggle('hidden', visible.length > 0);

    var signature = visible.map(function (m) {
      return [m.messageId, m.recipient, previewText(m), state.selectedId === m.messageId, state.newIds.has(m.messageId)].join('|');
    }).join('\n');

    if (!force && signature === state.listSignature) return;
    state.listSignature = signature;

    el.list.innerHTML = visible.map(function (m) {
      var provider = normalizeProvider(m.provider);
      var active = state.selectedId === m.messageId ? ' active' : '';
      var isNew = state.newIds.has(m.messageId) ? ' is-new' : '';
      var icon = provider === 'aliyun' ? '阿' : '赛';
      var label = provider === 'aliyun' ? '阿里云' : '赛邮';
      var extra = m.templateCode || m.project ? ('模板 ' + (m.templateCode || m.project)) : (m.appId ? ('AppID ' + m.appId) : '');
      return '' +
        '<button class="msg-item' + active + isNew + '" data-id="' + esc(m.messageId) + '">' +
          '<div class="platform-icon icon-' + provider + '">' + icon + '</div>' +
          '<div class="msg-main">' +
            '<div class="msg-row">' +
              '<div class="msg-title">' + esc(m.recipient || '(未填写手机号)') + '</div>' +
              '<div class="msg-time">' + esc(relativeTime(m.createdAt)) + '</div>' +
            '</div>' +
            '<div class="msg-summary">' + esc(previewText(m)) + '</div>' +
            '<div class="msg-foot">' +
              '<span class="chip chip-' + provider + '">' + label + '</span>' +
              '<span class="chip">' + esc(actionLabel(m)) + '</span>' +
              '<span class="msg-to">' + esc(extra) + '</span>' +
            '</div>' +
          '</div>' +
        '</button>';
    }).join('');
  }

  function renderStats() {
    var total = state.messages.length;
    var requests = state.requests.length;
    var failed = state.requests.filter(function (r) { return !r.success; }).length;
    var durations = state.requests.map(function (r) { return Number(r.durationMs) || 0; });
    var avg = durations.length ? durations.reduce(function (a, b) { return a + b; }, 0) / durations.length : 0;
    el.stats.innerHTML =
      '消息 <b>' + total + '</b> 条' +
      ' · 请求 <b>' + requests + '</b> 次' +
      ' · 失败 <b>' + failed + '</b>' +
      ' · 平均 <b>' + avg.toFixed(1) + '</b> ms';
  }

  function selectMessage(messageId) {
    if (state.selectedId === messageId) return;
    state.selectedId = messageId;
    state.detailRequest = null;
    state.detailSignature = '';
    renderList(true);
    renderDetail(true);
    ensureRequestDetail();
  }

  function selectedMessage() {
    return state.messages.find(function (m) { return m.messageId === state.selectedId; }) || null;
  }

  async function ensureRequestDetail() {
    var message = selectedMessage();
    if (!message || !message.requestId) {
      state.detailRequest = null;
      return;
    }
    if (state.detailRequest && state.detailRequest.id === message.requestId) return;
    if (state.detailRequestLoading) return;

    state.detailRequestLoading = true;
    try {
      state.detailRequest = await fetchJson('/__admin/requests/' + encodeURIComponent(message.requestId));
    } catch (e) {
      state.detailRequest = null;
    } finally {
      state.detailRequestLoading = false;
    }

    if (selectedMessage() && selectedMessage().requestId === (state.detailRequest && state.detailRequest.id)) {
      state.detailSignature = '';
      renderDetail(true);
    }
  }

  function renderDetail(force) {
    var message = selectedMessage();
    if (!message) {
      el.detail.classList.add('hidden');
      el.placeholder.classList.remove('hidden');
      return;
    }

    el.placeholder.classList.add('hidden');
    el.detail.classList.remove('hidden');

    var request = state.detailRequest && state.detailRequest.id === message.requestId
      ? state.detailRequest
      : null;

    var signature = JSON.stringify([message, request, state.view]);
    if (!force && signature === state.detailSignature) return;
    state.detailSignature = signature;

    var provider = normalizeProvider(message.provider);
    var isAliyun = provider === 'aliyun';

    el.dProvider.className = 'badge badge-' + provider;
    el.dProvider.textContent = isAliyun ? '阿里云' : '赛邮';
    el.dAction.textContent = isAliyun
      ? 'POST /?Action=SendSms'
      : 'POST /' + message.action + '.json';

    el.dTitle.textContent = message.recipient
      ? '短信发送至 ' + message.recipient
      : '短信';

    var meta = [];
    meta.push('发送时间 ' + formatDateTime(message.createdAt));
    meta.push('消息ID ' + message.messageId);
    if (message.appId) {
      meta.push((isAliyun ? 'AccessKeyId ' : 'AppID ') + message.appId);
    }
    if (message.templateCode) meta.push('模板 ' + message.templateCode);
    if (message.project) meta.push('模板标识 ' + message.project);
    if (message.signName) meta.push('签名 ' + message.signName);
    if (message.tag) meta.push('标签 ' + message.tag);
    if (message.content) {
      meta.push('字数 ' + message.content.length + ' · ' + segmentCount(message.content) + ' 条');
    }
    el.dMeta.innerHTML = meta.map(function (item) {
      return '<span>' + esc(item) + '</span>';
    }).join('');

    renderPhonePreview(message);
    renderCodeViews(message, request);

    el.viewTabs.forEach(function (tab) {
      tab.classList.toggle('active', tab.dataset.view === state.view);
    });

    var views = {
      preview: el.viewPreview,
      raw: el.viewRaw,
      payload: el.viewPayload,
      response: el.viewResponse
    };
    Object.keys(views).forEach(function (key) {
      views[key].classList.toggle('hidden', key !== state.view);
    });

    if (state.view === 'raw' && !request && message.requestId) {
      ensureRequestDetail();
    }
  }

  function renderPhonePreview(message) {
    var provider = normalizeProvider(message.provider);
    var sender = senderName(message);
    var initial = firstChar(sender);
    var bubble = previewBubble(message);
    var time = timeOnly(message.createdAt);
    var dateText = chatDate(message.createdAt);

    var note = provider === 'aliyun'
      ? '阿里云模板短信 · 模板编号 ' + (message.templateCode || '-') + '，实际文案由模板决定，此处按签名与模板参数展示。'
      : 'Mock 手机端预览 · 与调用方提交的短信内容一致，不会发送真实短信。';

    el.viewPreview.innerHTML = '' +
      '<div class="phone-frame">' +
        '<div class="phone-screen">' +
          '<div class="statusbar">' +
            '<span>' + esc(time) + '</span>' +
            '<span class="status-icons"><i class="sig"></i><i class="wifi"></i><i class="batt"></i></span>' +
          '</div>' +
          '<div class="sms-appbar">' +
            '<span class="appbar-back">‹</span>' +
            '<span class="appbar-contact avatar-' + provider + '">' + esc(initial) + '</span>' +
            '<div class="appbar-title">' +
              esc(sender) +
              '<small>短信 · 发送至 ' + esc(message.recipient || '-') + '</small>' +
            '</div>' +
            '<span class="appbar-more">⋮</span>' +
          '</div>' +
          '<div class="sms-chat">' +
            '<div class="chat-date">' + esc(dateText) + '</div>' +
            '<div class="chat-row">' +
              '<div class="avatar avatar-' + provider + '">' + esc(initial) + '</div>' +
              '<div class="chat-main">' +
                '<div class="sender">' + esc(sender) + '<span class="sender-tag">短信</span></div>' +
                '<div class="sms-bubble">' + esc(bubble) + '</div>' +
                '<div class="sms-time">' + esc(time) + '</div>' +
              '</div>' +
            '</div>' +
          '</div>' +
          '<div class="sms-composer">' +
            '<span class="composer-plus">+</span>' +
            '<div class="composer-field">短信</div>' +
          '</div>' +
        '</div>' +
      '</div>' +
      '<div class="preview-note">' + esc(note) + '</div>';
  }

  function renderCodeViews(message, request) {
    if (request) {
      el.viewRaw.textContent = JSON.stringify(request, null, 2);
    } else if (message.requestId) {
      el.viewRaw.textContent = '加载原始请求中…';
    } else {
      el.viewRaw.textContent = '该消息没有关联的请求记录。';
    }

    el.viewPayload.textContent = JSON.stringify(message, null, 2);
    el.viewResponse.textContent = request
      ? prettyOrRaw(request.responseBody)
      : (message.requestId ? '加载响应中…' : '无响应数据');
  }

  function setView(view) {
    state.view = view;
    state.detailSignature = '';
    renderDetail(true);
  }

  function previewText(message) {
    if (message.content && message.content.trim()) return message.content;
    if (message.provider === 'aliyun') {
      var params = templateParams(message.templateParam);
      var detail = params.map(function (p) { return p[0] + '=' + p[1]; }).join('，');
      return '模板 ' + (message.templateCode || '-') + (detail ? '：' + detail : '');
    }
    if (message.project) {
      var projectParams = templateParams(message.templateParam);
      var projectDetail = projectParams.map(function (p) { return p[0] + '=' + p[1]; }).join('，');
      return '模板 ' + message.project + (projectDetail ? '：' + projectDetail : '');
    }
    return '(空内容)';
  }

  function previewBubble(message) {
    if (message.content && message.content.trim()) return message.content;

    var params = templateParams(message.templateParam);
    var lines = [];

    if (normalizeProvider(message.provider) === 'aliyun') {
      var sig = signatureText(message);
      if (sig) lines.push(sig);
      params.forEach(function (p) { lines.push(p[0] + '：' + p[1]); });
      if (!params.length) lines.push('（无模板参数）');
      return lines.join('\n');
    }

    if (message.project) {
      lines.push('【模板 ' + message.project + '】');
      params.forEach(function (p) { lines.push(p[0] + '：' + p[1]); });
      if (!params.length) lines.push('（无模板参数）');
      return lines.join('\n');
    }

    return '(空内容)';
  }

  function senderName(message) {
    if (message.signName) {
      return stripBrackets(message.signName) || 'AskForm';
    }
    var sig = signatureText(message);
    if (sig) return stripBrackets(sig);
    return 'AskForm';
  }

  function signatureText(message) {
    if (message.signName) {
      var name = stripBrackets(message.signName);
      return name ? '【' + name + '】' : '';
    }
    if (message.content) {
      var match = message.content.match(/^【[^】]{1,16}】/);
      if (match) return match[0];
    }
    return '';
  }

  function stripBrackets(value) {
    return String(value || '').replace(/^【/, '').replace(/】$/, '').trim();
  }

  function templateParams(value) {
    if (!value) return [];
    try {
      var parsed = JSON.parse(value);
      if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return [];
      return Object.keys(parsed).map(function (key) {
        var val = parsed[key];
        return [key, val === null || val === undefined ? '' : String(val)];
      });
    } catch (e) {
      return [];
    }
  }

  function normalizeProvider(provider) {
    return provider === 'aliyun' ? 'aliyun' : 'submail';
  }

  function actionLabel(message) {
    if (normalizeProvider(message.provider) === 'aliyun') return '模板短信';
    switch (message.action) {
      case 'sms/send': return '国内短信';
      case 'sms/xsend': return '国内模板';
      case 'internationalsms/send': return '国际短信';
      case 'internationalsms/xsend': return '国际模板';
      default: return message.action || '短信';
    }
  }

  function segmentCount(content) {
    var length = content.length;
    return length <= 70 ? 1 : Math.ceil(length / 67);
  }

  function firstChar(value) {
    var text = String(value || '短').trim();
    return text ? Array.from(text)[0] : '短';
  }

  function prettyOrRaw(value) {
    if (value === null || value === undefined || value === '') return '(空)';
    if (typeof value === 'object') return JSON.stringify(value, null, 2);
    try {
      return JSON.stringify(JSON.parse(value), null, 2);
    } catch (e) {
      return String(value);
    }
  }

  function relativeTime(value) {
    var date = new Date(value);
    if (isNaN(date.getTime())) return '';
    var diff = Date.now() - date.getTime();
    if (diff < 0) diff = 0;
    var minutes = Math.floor(diff / 60000);
    if (minutes < 1) return '刚刚';
    if (minutes < 60) return minutes + ' 分钟前';
    var now = new Date();
    if (sameDay(date, now)) return pad(date.getHours()) + ':' + pad(date.getMinutes());
    return pad(date.getMonth() + 1) + '-' + pad(date.getDate()) + ' ' + pad(date.getHours()) + ':' + pad(date.getMinutes());
  }

  function formatDateTime(value) {
    var date = new Date(value);
    if (isNaN(date.getTime())) return '';
    return date.getFullYear() + '-' + pad(date.getMonth() + 1) + '-' + pad(date.getDate()) +
      ' ' + pad(date.getHours()) + ':' + pad(date.getMinutes()) + ':' + pad(date.getSeconds());
  }

  function chatDate(value) {
    var date = new Date(value);
    if (isNaN(date.getTime())) return '今天';
    var now = new Date();
    if (sameDay(date, now)) return '今天 ' + timeOnly(value);
    return pad(date.getMonth() + 1) + '月' + pad(date.getDate()) + '日 ' + timeOnly(value);
  }

  function timeOnly(value) {
    var date = new Date(value);
    if (isNaN(date.getTime())) return '10:41';
    return pad(date.getHours()) + ':' + pad(date.getMinutes());
  }

  function sameDay(a, b) {
    return a.getFullYear() === b.getFullYear() &&
      a.getMonth() === b.getMonth() &&
      a.getDate() === b.getDate();
  }

  function pad(value) {
    return value < 10 ? '0' + value : String(value);
  }

  function esc(value) {
    return String(value === null || value === undefined ? '' : value)
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  }

  function exportMessages() {
    if (!state.messages.length) {
      showToast('暂无可导出的短信');
      return;
    }
    var blob = new Blob([JSON.stringify(state.messages, null, 2)], { type: 'application/json;charset=utf-8' });
    var url = URL.createObjectURL(blob);
    var stamp = new Date().toISOString().replace(/[-:T]/g, '').slice(0, 14);
    var link = document.createElement('a');
    link.href = url;
    link.download = 'smsmock-messages-' + stamp + '.json';
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
    showToast('已导出 ' + state.messages.length + ' 条短信');
  }

  function copySelectedJson() {
    var message = selectedMessage();
    if (!message) return;
    copyText(JSON.stringify(message, null, 2)).then(function () {
      showToast('已复制短信 JSON');
    }, function () {
      showToast('复制失败');
    });
  }

  function copyText(text) {
    if (navigator.clipboard && navigator.clipboard.writeText) {
      return navigator.clipboard.writeText(text);
    }
    return new Promise(function (resolve, reject) {
      try {
        var area = document.createElement('textarea');
        area.value = text;
        area.style.position = 'fixed';
        area.style.opacity = '0';
        document.body.appendChild(area);
        area.select();
        document.execCommand('copy');
        area.remove();
        resolve();
      } catch (e) {
        reject(e);
      }
    });
  }

  async function deleteSelected() {
    var message = selectedMessage();
    if (!message) return;
    try {
      await fetchJson('/__admin/messages/' + encodeURIComponent(message.messageId), { method: 'DELETE' });
      state.messages = state.messages.filter(function (m) { return m.messageId !== message.messageId; });
      state.selectedId = state.messages.length ? state.messages[0].messageId : null;
      state.detailRequest = null;
      state.detailSignature = '';
      if (state.selectedId) ensureRequestDetail();
      renderAll(true);
      showToast('已删除');
    } catch (e) {
      showToast('删除失败：' + e.message);
    }
  }

  function showToast(text) {
    el.toast.textContent = text;
    el.toast.classList.add('show');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(function () {
      el.toast.classList.remove('show');
    }, 2200);
  }
})();
