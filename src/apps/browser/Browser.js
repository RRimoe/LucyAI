// 1.12 Lucy's browser: what Lucy sees of a page and where she acts. Runs in an isolated world, so the page can neither
// read nor change it. Field contents are never returned; passwords, codes and cards are not even listed.
(function () {
  'use strict';
  if (self.lucy) return;
  var ids = new WeakMap(), found = new Map(), next = 1;
  var LISTED = 'a[href],button,input,textarea,select,summary,[contenteditable=""],[contenteditable=true],[contenteditable=plaintext-only],' +
    '[role=button],[role=link],[role=tab],[role=menuitem],[role=menuitemcheckbox],[role=menuitemradio],[role=option],[role=checkbox],' +
    '[role=switch],[role=radio],[role=treeitem],[role=textbox],[role=searchbox],[role=combobox],[onclick]';
  var ROLES = { button: 'button', link: 'link', tab: 'tab', menuitem: 'menuitem', menuitemcheckbox: 'menuitem', menuitemradio: 'menuitem',
    option: 'listitem', checkbox: 'checkbox', 'switch': 'checkbox', radio: 'radio', treeitem: 'treeitem', textbox: 'edit', searchbox: 'edit' };
  var TYPES = { button: 'button', submit: 'button', reset: 'button', image: 'button', checkbox: 'checkbox', radio: 'radio' };
  var SKIP = { hidden: 1, password: 1, file: 1, color: 1, range: 1 };
  var SECRET = /\b(?:password|passwd|passphrase|passcode|pin|puk|otp|cvv2?|cvc2?|iban|codice (?:di )?(?:sicurezza|verifica|otp)|security code|verification code|one time code|numero (?:della )?carta|card number)\b/;
  var TO = /^(?:a|to|cc|ccn|bcc|destinatari[oa]?|recipients?|(?:campo )?(?:a|to|cc|ccn|bcc) (?:destinatari\w*|recipients?|field)|(?:destinatari\w*|recipients?) .{0,24}|(?:to|cc|bcc) recipients?|aggiungi destinatari\w*|add recipients?|invia a|send to)$/;

  function clean(text, max) {
    text = String(text || '').replace(/[\u0000-\u001f\u007f-\u009f\u200b-\u200f\u2028-\u202e\u2060-\u206f\ufeff\s]+/g, ' ').trim();
    return text.length > max ? text.slice(0, max).trim() : text;
  }
  function plain(text) {
    return clean(text, 200).toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/[^a-z0-9]+/g, ' ').trim();
  }
  function tag(el) { return el.localName; }
  function secret(el) {
    if (el.type === 'password') return true;
    if (tag(el) !== 'input' && tag(el) !== 'textarea') return false;
    if (/\b(?:cc-(?:number|csc|exp\S*)|one-time-code|(?:current|new)-password)\b/.test(el.autocomplete || '')) return true;
    return SECRET.test(plain(label(el) + ' ' + (el.name || '') + ' ' + el.id));
  }
  function editable(el) {
    var t = tag(el), role = el.getAttribute('role');
    if (t === 'textarea') return true;
    if (t === 'input') return !TYPES[el.type] && !SKIP[el.type];
    return el.isContentEditable && (role === 'textbox' || role === 'searchbox' || !role || role === 'combobox');
  }
  function role(el) {
    var t = tag(el), r = (el.getAttribute('role') || '').split(' ')[0];
    if (editable(el)) return 'edit';
    if (t === 'input') return TYPES[el.type];
    if (t === 'select') return 'combobox';
    if (r === 'textbox' || r === 'searchbox') return null; // Said to be a field, but nothing can be typed in it.
    if (r === 'combobox') return 'button';
    return ROLES[r] || (t === 'a' ? 'link' : 'button');
  }
  function byIds(el, names) {
    return names.split(/\s+/).map(function (id) { var o = id && el.getRootNode().getElementById && el.getRootNode().getElementById(id); return o ? o.textContent : ''; }).join(' ');
  }
  // The name of a field never comes from what is written in it.
  function label(el) {
    var by = el.getAttribute('aria-labelledby'), name = by ? clean(byIds(el, by), 80) : '';
    if (!name) name = clean(el.getAttribute('aria-label'), 80);
    if (!name && el.labels && el.labels.length) name = clean(Array.prototype.map.call(el.labels, function (l) {
      var copy = l.cloneNode(true);
      copy.querySelectorAll('input,select,textarea,script,style').forEach(function (x) { x.remove(); });
      return copy.textContent; }).join(' '), 80);
    if (name) return name;
    var t = tag(el);
    if (editable(el) || t === 'select') return clean(el.getAttribute('placeholder') || el.getAttribute('data-placeholder') || el.title || el.name, 80);
    if (t === 'input') return clean(el.type === 'image' ? el.alt || el.title : el.value || el.title || (el.type === 'submit' ? 'Submit' : ''), 80);
    name = clean(el.innerText, 80);
    if (!name) {
      var image = el.querySelector('img[alt],svg title,[aria-label],[title]');
      name = clean(image ? image.getAttribute('alt') || image.getAttribute('aria-label') || image.getAttribute('title') || image.textContent : '', 80);
    }
    return name || clean(el.title, 80);
  }
  // A drawn checkbox hides the real one: its label is what the user clicks.
  function shown(el) {
    var r = el.getBoundingClientRect();
    if ((el.type === 'checkbox' || el.type === 'radio') && el.labels && el.labels.length && (r.width < 3 || r.height < 3 || getComputedStyle(el).opacity === '0')) return el.labels[0];
    return el;
  }
  function visible(el) {
    var r = el.getBoundingClientRect();
    if (r.width < 3 || r.height < 3) return false;
    return el.checkVisibility ? el.checkVisibility({ opacityProperty: true, visibilityProperty: true }) : getComputedStyle(el).visibility === 'visible';
  }
  // Position in the window, through the frames of the same site.
  function box(el) {
    var r = el.getBoundingClientRect(), x = r.left, y = r.top, view = el.ownerDocument.defaultView;
    var out = { left: x, top: y, width: r.width, height: r.height };
    while (view && view !== self && view.frameElement) {
      var f = view.frameElement, fr = f.getBoundingClientRect();
      out.left += fr.left + f.clientLeft;
      out.top += fr.top + f.clientTop;
      view = f.ownerDocument.defaultView;
    }
    return out;
  }
  function inside(b) { return b.left + b.width > 0 && b.top + b.height > 0 && b.left < innerWidth && b.top < innerHeight; }
  function able(el) { return !el.disabled && !el.closest('[aria-disabled=true],[inert],fieldset:disabled') && !(editable(el) && el.readOnly); }

  function walk(root, take, depth) {
    var all = root.querySelectorAll('*');
    for (var i = 0; i < all.length; i++) {
      var el = all[i];
      if (el.matches(LISTED)) take(el);
      if (depth > 6) continue;
      if (el.shadowRoot) walk(el.shadowRoot, take, depth + 1);
      if (tag(el) === 'iframe' || tag(el) === 'frame') {
        var inner = null;
        try { inner = el.contentDocument; } catch (e) { }
        if (inner && inner.documentElement && visible(el)) walk(inner, take, depth + 1);
      }
    }
  }
  function idOf(el) {
    var id = ids.get(el);
    if (!id) {
      if (next > 8000) { ids = new WeakMap(); found.clear(); next = 1; }
      id = 'e' + next++;
      ids.set(el, id);
      found.set(id, new WeakRef(el));
    }
    return id;
  }
  function formOf(el) { return el.form || el.closest('form'); }
  // Pressing it sends a form with content, whatever the button is called.
  function submits(el) {
    var form = formOf(el), t = tag(el);
    if (!form || !((t === 'button' && el.type === 'submit') || (t === 'input' && (el.type === 'submit' || el.type === 'image')))) return false;
    return (el.getAttribute('formmethod') || form.method || 'get').toLowerCase() !== 'get' || hasSecret(form);
  }
  function hasSecret(form) { return Array.prototype.some.call(form.elements || [], secret); }
  function searches(el) {
    var form = formOf(el);
    if (form && hasSecret(form)) return false;
    return el.type === 'search' || el.getAttribute('role') === 'searchbox' || !!el.closest('[role=search],search') ||
      (!!form && tag(el) === 'input' && (form.getAttribute('method') || 'get').toLowerCase() === 'get' && form.hasAttribute('action'));
  }

  function read(far, max) {
    var near = [], rest = [], login = false, seen = new Set();
    walk(document, function (el) {
      if (el.type === 'password' && visible(el)) login = true;
      if (SKIP[el.type] && tag(el) === 'input') return;
      if (secret(el)) return;
      var r = role(el), at = shown(el);
      if (!r || !visible(at)) return;
      var name = label(el);
      if (!name) return;
      var b = box(at), here = inside(b);
      if (!here && !far) { rest.push(null); return; }
      // A link around a button, a row that is its own link: the same thing once.
      var key = r + '|' + name + '|' + Math.round(b.left / 4) + '|' + Math.round(b.top / 4);
      if (seen.has(key)) return;
      seen.add(key);
      var item = { role: r, name: name, el: el };
      if (!able(el)) item.enabled = false;
      if (r === 'edit' && TO.test(plain(name))) item.to = true;
      if (r === 'edit' && searches(el)) item.search = true;
      if (r === 'button' && submits(el)) item.submit = true;
      (here ? near : rest).push(item);
    }, 0);
    var items = near.concat(far ? rest : []).slice(0, max).map(function (i) { i.id = idOf(i.el); delete i.el; return i; });
    var focus = deepFocus();
    return { url: location.href, title: clean(document.title, 200), ready: document.readyState !== 'loading', login: login, more: !far && rest.length > 0,
      focus: focus && editable(focus) && !secret(focus) ? idOf(focus) : '', items: items };
  }
  function deepFocus() {
    var el = document.activeElement;
    for (var i = 0; el && i < 8; i++) {
      if (el.shadowRoot && el.shadowRoot.activeElement) el = el.shadowRoot.activeElement;
      else if (tag(el) === 'iframe') { var d = null; try { d = el.contentDocument; } catch (e) { } if (!d) return null; el = d.activeElement; }
      else break;
    }
    return el;
  }
  // The control again, only when it is still what Lucy saw: pages change under the finger.
  function get(id, name) {
    var ref = found.get(id), el = ref && ref.deref();
    if (!el || !el.isConnected || !visible(shown(el))) return { why: 'gone' };
    if (secret(el)) return { why: 'secret' };
    if (label(el) !== name) return { why: 'changed' };
    if (!able(el)) return { why: 'disabled' };
    return { el: el };
  }
  function place(id, name) {
    var got = get(id, name);
    if (!got.el) return got;
    var at = shown(got.el), b = box(at);
    if (b.top < 0 || b.left < 0 || b.top + b.height > innerHeight || b.left + b.width > innerWidth) at.scrollIntoView({ block: 'center', inline: 'nearest', behavior: 'instant' });
    // A link on two lines has a hole in the middle: the first piece that shows is the one to press.
    b = box(at);
    var outer = at.getBoundingClientRect(), pieces = at.getClientRects(), doc = at.ownerDocument, root = at.getRootNode();
    for (var i = 0; i < pieces.length && i < 6; i++) {
      var x = pieces[i].left + pieces[i].width / 2, y = pieces[i].top + pieces[i].height / 2;
      var hit = (root.elementFromPoint ? root : doc).elementFromPoint(x, y);
      if (hit && (hit === at || at.contains(hit) || (hit.shadowRoot && hit.contains(at))))
        return { ok: true, hit: true, x: x + b.left - outer.left, y: y + b.top - outer.top, risky: submits(got.el), popup: tag(got.el) === 'select' };
    }
    return { ok: true, hit: false, risky: submits(got.el), popup: tag(got.el) === 'select' };
  }
  function click(id, name) {
    var got = get(id, name);
    if (!got.el) return got;
    shown(got.el).click();
    return { ok: true };
  }
  function focus(id, name) {
    var got = get(id, name), el = got.el;
    if (!el) return got;
    if (!editable(el)) return { why: 'notfield' };
    if (TO.test(plain(label(el)))) return { why: 'recipient' };
    el.scrollIntoView({ block: 'nearest', behavior: 'instant' });
    el.focus();
    if (tag(el) === 'input') el.select();
    else if (tag(el) === 'textarea') el.setSelectionRange(0, 0);
    else { var range = el.ownerDocument.createRange(); range.selectNodeContents(el); range.collapse(true); var s = el.ownerDocument.getSelection(); s.removeAllRanges(); s.addRange(range); }
    var now = deepFocus();
    return now === el || el.contains(now) ? { ok: true, line: tag(el) === 'input', search: searches(el),
      filled: !!squeeze(el.value === undefined ? el.innerText : el.value) } : { why: 'nofocus' };
  }
  function squeeze(text) { return String(text || '').replace(/\s+/g, ''); }
  function wrote(id, text) {
    var ref = found.get(id), el = ref && ref.deref();
    if (!el || !el.isConnected) return { why: 'gone' };
    return squeeze(el.value === undefined ? el.innerText : el.value).indexOf(squeeze(text)) >= 0 ? { ok: true } : { why: 'notwritten' };
  }
  function choose(id, name, option) {
    var got = get(id, name), el = got.el;
    if (!el) return got;
    if (tag(el) !== 'select') return { why: 'notfield' };
    var want = plain(option), list = Array.prototype.filter.call(el.options, function (o) { return !o.disabled; });
    var hits = list.filter(function (o) { return plain(o.text) === want; });
    if (!hits.length) hits = list.filter(function (o) { return want && (' ' + plain(o.text) + ' ').indexOf(' ' + want + ' ') >= 0; });
    if (hits.length !== 1) return { why: 'nooption', options: list.slice(0, 12).map(function (o) { return clean(o.text, 40); }) };
    el.value = hits[0].value;
    hits[0].selected = true;
    el.dispatchEvent(new Event('input', { bubbles: true }));
    el.dispatchEvent(new Event('change', { bubbles: true }));
    return { ok: true, chosen: clean(hits[0].text, 80) };
  }
  // Enter only starts a search. Anything else that Enter would send waits for the user's yes.
  function enter(id) {
    var ref = found.get(id), el = ref && ref.deref();
    if (!el || !el.isConnected || deepFocus() !== el) return { why: 'nofocus' };
    return { ok: true, search: searches(el) };
  }
  function scroll(down) {
    var at = document.elementFromPoint(innerWidth / 2, innerHeight / 2);
    while (at && !(at.scrollHeight > at.clientHeight + 4 && /auto|scroll|overlay/.test(getComputedStyle(at).overflowY))) at = at.parentElement;
    at = at || document.scrollingElement || document.documentElement;
    var before = at.scrollTop;
    at.scrollBy({ top: (down ? 1 : -1) * Math.max(120, Math.min(innerHeight, at.clientHeight) * .85), behavior: 'instant' });
    return { ok: Math.abs(at.scrollTop - before) > 1 };
  }
  // Something the user wrote and has not sent: this page must not be unloaded to save memory.
  function dirty() {
    var yes = false;
    walk(document, function (el) {
      if (yes || el.type === 'hidden') return;
      if (tag(el) === 'input' || tag(el) === 'textarea') yes = el.type === 'checkbox' || el.type === 'radio' ? el.checked !== el.defaultChecked : TYPES[el.type] !== 'button' && el.value !== el.defaultValue;
      else if (el.isContentEditable) yes = !!squeeze(el.innerText);
    }, 0);
    return { ok: true, dirty: yes };
  }
  function text(max) {
    var main = null, best = 0;
    document.querySelectorAll('article,main,[role=main]').forEach(function (el) { var n = visible(el) ? el.innerText.length : 0; if (n > best) { best = n; main = el; } });
    var all = document.body ? document.body.innerText : '';
    var value = (main && best > 400 && best > all.length * .25 ? main.innerText : all).replace(/[ \t\u00a0]+/g, ' ').replace(/\s*\n\s*\n\s*/g, '\n\n').trim();
    return { url: location.href, title: clean(document.title, 200), text: value.slice(0, max), cut: value.length > max };
  }
  self.lucy = { read: read, place: place, click: click, focus: focus, wrote: wrote, choose: choose, enter: enter, scroll: scroll, dirty: dirty, text: text };
})();
