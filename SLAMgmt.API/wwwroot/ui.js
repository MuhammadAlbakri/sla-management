// ui.js – lightweight modal & toast helpers (no browser prompts)
(function () {
    function ensureDOM() {
        if (document.getElementById('ui-overlay')) return;
        const overlay = document.createElement('div');
        overlay.className = 'ui-overlay'; overlay.id = 'ui-overlay';
        overlay.innerHTML = `
      <div class="ui-modal" role="dialog" aria-modal="true" aria-labelledby="ui-title">
        <div class="ui-head">
          <div id="ui-title">Notification</div>
          <button class="ui-close" id="ui-close" aria-label="Close">✕</button>
        </div>
        <div class="ui-body" id="ui-body">Message</div>
        <div class="ui-actions" id="ui-actions"></div>
      </div>`;
        document.body.appendChild(overlay);

        const toast = document.createElement('div');
        toast.className = 'toast'; toast.id = 'toast';
        document.body.appendChild(toast);

        overlay.addEventListener('click', (e) => { if (e.target === overlay) close(); });
        document.getElementById('ui-close').addEventListener('click', close);
    }

    function open(title, body, buttons) {
        ensureDOM();
        document.getElementById('ui-title').textContent = title || 'Notification';
        const bodyEl = document.getElementById('ui-body');
        bodyEl.innerHTML = '';
        if (typeof body === 'string') bodyEl.textContent = body; else bodyEl.appendChild(body);

        const act = document.getElementById('ui-actions');
        act.innerHTML = '';
        buttons.forEach(b => {
            const btn = document.createElement('button');
            btn.className = 'btn ' + (b.variant || 'btn-primary');
            btn.textContent = b.text;
            btn.addEventListener('click', () => { if (b.onClick) b.onClick(); close(); });
            act.appendChild(btn);
        });

        document.getElementById('ui-overlay').classList.add('show');
    }

    function close() {
        const ov = document.getElementById('ui-overlay');
        if (ov) ov.classList.remove('show');
    }

    function toast(message, type = 'ok', timeout = 3500) {
        ensureDOM();
        const box = document.createElement('div');
        box.className = 'toast-item ' + (type || '');
        box.textContent = message;
        const host = document.getElementById('toast');
        host.appendChild(box);
        setTimeout(() => {
            box.style.opacity = '0'; box.style.transform = 'translateY(8px)';
            setTimeout(() => box.remove(), 300);
        }, timeout);
    }

    function alert(message, title = 'Alert') {
        return new Promise(resolve => {
            open(title, message, [{ text: 'OK', variant: 'btn-primary', onClick: () => resolve(true) }]);
        });
    }

    function confirm(message, title = 'Please confirm') {
        return new Promise(resolve => {
            open(title, message, [
                { text: 'Cancel', variant: 'btn-outline', onClick: () => resolve(false) },
                { text: 'Confirm', variant: 'btn-primary', onClick: () => resolve(true) }
            ]);
        });
    }

    function prompt(message, placeholder = '', title = 'Input required', initial = '') {
        return new Promise(resolve => {
            const wrap = document.createElement('div');
            const input = document.createElement('input');
            input.type = 'text'; input.placeholder = placeholder; input.value = initial || '';
            wrap.append(document.createTextNode(message), document.createElement('br'), input);
            open(title, wrap, [
                { text: 'Cancel', variant: 'btn-outline', onClick: () => resolve(null) },
                { text: 'OK', variant: 'btn-primary', onClick: () => resolve(input.value.trim()) }
            ]);
            setTimeout(() => input.focus(), 50);
        });
    }

    window.ui = { alert, confirm, prompt, toast };
})();
