// common.js
window.api = async function api(path, options = {}) {
    const token = localStorage.getItem('token') || '';
    const sbuId = localStorage.getItem('sbuId') || '';
    const isLoginPage = typeof location !== 'undefined' && location.pathname.toLowerCase().includes('/login.html');

    const headers = Object.assign({}, options.headers || {});
    const hasFormData = (options.body && typeof FormData !== 'undefined' && options.body instanceof FormData);
    const noAuth = options.noAuth === true;

    if (!hasFormData && !headers['Content-Type'] && !headers['content-type']) {
        headers['Content-Type'] = 'application/json';
    }
    if (!noAuth && token) headers['Authorization'] = `Bearer ${token}`;
    if (sbuId) headers['X-SBU'] = sbuId;

    let body = options.body;
    if (!hasFormData && body && typeof body === 'object' && !(body instanceof Blob)) {
        body = JSON.stringify(body);
    }

    // ✅ correct spread
    const res = await fetch(path, { ...options, headers, body });

    if (res.status === 401 && !isLoginPage) {
        localStorage.removeItem('token');
        sessionStorage.setItem('postLoginRedirect', location.href);
        location.href = '/login.html';
        return;
    }

    if (res.status === 204 || res.status === 205) return null;

    const ct = (res.headers.get('content-type') || '').toLowerCase();

    if (!res.ok) {
        let msg = `Request failed (${res.status})`;
        try {
            if (ct.includes('application/json')) {
                const j = await res.json();
                msg = j?.message || j?.error || JSON.stringify(j);
            } else {
                const t = await res.text();
                if (t) msg = t;
            }
        } catch (_) { /* ignore */ }

        if (window.notify?.error) window.notify.error(msg);
        else console.error(msg);
        throw new Error(msg);
    }

    if (ct.includes('application/json')) return await res.json();
    if (ct.includes('application/pdf') || ct.includes('application/octet-stream')) return await res.blob();
    return await res.text();
};


// ============ Loading State Utilities ============

window.showLoading = function (message = 'Loading...') {
    // Remove existing loader if any
    hideLoading();

    const loader = document.createElement('div');
    loader.id = 'globalLoader';
    loader.innerHTML = `
        <div style="position: fixed; top: 0; left: 0; right: 0; bottom: 0; background: rgba(0,0,0,0.5); display: flex; align-items: center; justify-content: center; z-index: 9999;">
            <div style="background: white; padding: 2rem 3rem; border-radius: 0.75rem; text-align: center; box-shadow: 0 10px 40px rgba(0,0,0,0.3);">
                <div class="spinner" style="width: 48px; height: 48px; border: 4px solid #f3f3f3; border-top: 4px solid var(--royal-green, #006937); border-radius: 50%; animation: spin 1s linear infinite; margin: 0 auto 1rem;"></div>
                <p style="margin: 0; font-size: 1rem; color: #333; font-weight: 600;">${message}</p>
            </div>
        </div>
    `;

    // Add spinner animation if not already in page
    if (!document.getElementById('spinnerStyle')) {
        const style = document.createElement('style');
        style.id = 'spinnerStyle';
        style.textContent = '@keyframes spin { 0% { transform: rotate(0deg); } 100% { transform: rotate(360deg); } }';
        document.head.appendChild(style);
    }

    document.body.appendChild(loader);
};

window.hideLoading = function () {
    const loader = document.getElementById('globalLoader');
    if (loader) loader.remove();
};

// ============ Notification Utilities ============

window.showNotification = function (message, type = 'info') {
    const notification = document.createElement('div');
    notification.className = 'notification';

    const colors = {
        success: '#10b981',
        error: '#ef4444',
        warning: '#f59e0b',
        info: '#3b82f6'
    };

    const icons = {
        success: '✓',
        error: '✕',
        warning: '⚠',
        info: 'ℹ'
    };

    notification.style.cssText = `
        position: fixed;
        top: 20px;
        right: 20px;
        background: white;
        color: #333;
        padding: 1rem 1.5rem;
        border-radius: 0.5rem;
        box-shadow: 0 10px 40px rgba(0,0,0,0.2);
        z-index: 10000;
        display: flex;
        align-items: center;
        gap: 0.75rem;
        max-width: 400px;
        border-left: 4px solid ${colors[type] || colors.info};
        animation: slideIn 0.3s ease-out;
    `;

    notification.innerHTML = `
        <span style="font-size: 1.25rem; font-weight: bold; color: ${colors[type] || colors.info};">${icons[type] || icons.info}</span>
        <span style="flex: 1;">${message}</span>
        <button onclick="this.parentElement.remove()" style="background: none; border: none; font-size: 1.25rem; cursor: pointer; color: #999; padding: 0; margin: 0;">&times;</button>
    `;

    // Add animation if not already in page
    if (!document.getElementById('notificationStyle')) {
        const style = document.createElement('style');
        style.id = 'notificationStyle';
        style.textContent = `
            @keyframes slideIn {
                from { transform: translateX(100%); opacity: 0; }
                to { transform: translateX(0); opacity: 1; }
            }
            @keyframes slideOut {
                from { transform: translateX(0); opacity: 1; }
                to { transform: translateX(100%); opacity: 0; }
            }
        `;
        document.head.appendChild(style);
    }

    document.body.appendChild(notification);

    // Auto-remove after 4 seconds
    setTimeout(() => {
        notification.style.animation = 'slideOut 0.3s ease-out';
        setTimeout(() => {
            if (document.body.contains(notification)) {
                notification.remove();
            }
        }, 300);
    }, 4000);
};

