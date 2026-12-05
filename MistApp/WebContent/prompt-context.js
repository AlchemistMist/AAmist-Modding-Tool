// Author: AAmistAI
(() => {
const t=(key,fallback,...values)=>globalThis.mistWebText?.format(key,fallback,...values)
 ?? fallback.replace(/\{(\d+)\}/g,(token,index)=>index<values.length?String(values[index]):token);

  if (window !== window.top || window.mistPromptContext) return;
  const providers = new WeakMap();
  let pending = null, active = null, sequence = 0, pageMenu = false, openMenu = null;
  const documentId = Date.now() + ':' + Math.random();
  window.mistPromptContext = {
    provide(element, describe) { providers.set(element, describe); },
    usePageMenu(label = 'Armour context') { pageMenu = label; },
    copy(fields) {
      window.chrome.webview.postMessage({
        kind: 'mist.copyForPrompt',
        fields: fields.slice(0, 28).map(([label, value]) => [label.slice(0, 80), String(value).slice(0, 361)])
      });
    },
    take() {
      active = pending;
      pending = null;
      if (!active || performance.now() - active.created > 2000) return null;
      const {token, fields, actions} = active;
      return {token, fields, actions: actions.map(({label, enabled}) => ({label, enabled}))};
    },
    run(token, index) {
      if (active?.token !== token) return;
      const action = active.actions[index];
      active = null;
      if (action?.enabled) action.run();
    }
  };
  function closeMenu(restoreFocus = false) {
    if (!openMenu) return;
    const { menu, trigger } = openMenu;
    openMenu = null;
    menu.remove();
    if (restoreFocus && trigger.isConnected) trigger.focus({ preventScroll: true });
  }
  function showMenu(event, trigger, fields, actions) {
    event.preventDefault();
    const menu = document.createElement('div');
    menu.className = 'mist-page-context-menu';
    menu.setAttribute('role', 'menu');
    menu.setAttribute('aria-label', pageMenu);
    const addItem = (label, run, enabled = true) => {
      const item = document.createElement('button');
      item.type = 'button';
      item.setAttribute('role', 'menuitem');
      item.textContent = label;
      item.disabled = !enabled;
      item.addEventListener('click', () => { closeMenu(true); run(); });
      menu.append(item);
    };
    addItem(t("CommonWeb.CopyForPrompt","Copy for Prompt"), () => window.mistPromptContext.copy(fields));
    for (const action of actions) addItem(action.label, action.run, action.enabled);
    (trigger.closest('dialog[open]') ?? document.body).append(menu);
    openMenu = { menu, trigger };
    const box = trigger.getBoundingClientRect();
    const pointer = event.button === 2;
    const limit = trigger.closest('#piece-scroll')?.getBoundingClientRect().right ?? window.innerWidth;
    menu.style.left = Math.max(4, Math.min(pointer ? event.clientX : box.left, limit - menu.offsetWidth - 4)) + 'px';
    menu.style.top = Math.max(4, Math.min(pointer ? event.clientY : box.bottom, window.innerHeight - menu.offsetHeight - 4)) + 'px';
    menu.firstElementChild.focus({ preventScroll: true });
    menu.addEventListener('keydown', event => {
      if (event.key === 'Escape') { event.preventDefault(); closeMenu(true); return; }
      if (event.key === 'Tab') { closeMenu(true); return; }
      if (!['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) return;
      event.preventDefault();
      const items = [...menu.querySelectorAll('button:not(:disabled)')];
      const current = items.indexOf(document.activeElement);
      const step = event.key === 'ArrowDown' ? 1 : -1;
      items[event.key === 'Home' ? 0 : event.key === 'End' ? items.length - 1 :
        (current + step + items.length) % items.length].focus({ preventScroll: true });
    });
  }
  document.addEventListener('pointerdown', event => {
    if (openMenu && !openMenu.menu.contains(event.target)) closeMenu();
  }, true);
  window.addEventListener('blur', () => closeMenu());
  window.addEventListener('resize', () => closeMenu());
  window.addEventListener('contextmenu', event => {
    pending = active = null;
    if (!(event.target instanceof Element) || event.target.closest('input[type=password],[data-prompt-exclude]')) return;
    if (openMenu?.menu.contains(event.target)) { event.preventDefault(); return; }
    closeMenu();
    const hit = event.target;
    const subject = hit.closest('button,input,select,textarea,a,label,th,td,[role]') ?? hit;
    const fields = [], actions = [];
    function add(label, value) {
      if (fields.length < 28 && ['string', 'number', 'boolean'].includes(typeof value) && value !== '')
        fields.push([label.slice(0, 80), String(value).slice(0, 361)]);
    }
    const identify = node => node.tagName.toLowerCase() + (node.id ? ' #' + node.id : '')
      + (node.getAttribute('role') ? ' [role: ' + node.getAttribute('role') + ']' : '');
    add('Page', location.pathname.split('/').pop());
    add('Element', identify(subject));
    const parent = subject.parentElement?.closest('[id]');
    if (parent) add('Location', identify(parent));
    const label = subject.getAttribute('aria-label') || subject.getAttribute('placeholder')
      || subject.labels?.[0]?.textContent || subject.getAttribute('title');
    // Read displayed labels, not input values or entire panel/table contents.
    const walker = document.createTreeWalker(subject, NodeFilter.SHOW_TEXT);
    const first = subject.matches('button,label,a,th,td,[role=button]') && walker.nextNode();
    add('Label', label || (first ? first.nodeValue.trim() : ''));
    const size = subject.getBoundingClientRect();
    add('Size (CSS pixels)', Math.round(size.width) + ' × ' + Math.round(size.height));
    let ancestor = hit;
    for (let depth = 0; ancestor && depth < 32; depth++, ancestor = ancestor.parentElement) {
      const describe = providers.get(ancestor);
      if (!describe) continue;
      describe(add, (label, run, enabled = true) => actions.push({label, run, enabled}));
      break;
    }
    if (pageMenu && !hit.closest('input[type=text],input[type=search],input:not([type]),textarea,[contenteditable=true]'))
      showMenu(event, subject, fields, actions);
    else pending = {token: documentId + ':' + (++sequence), fields, actions, created: performance.now()};
  }, true);
})();
