// auth-guard.js — minimal, robust guard that works with localStorage["token"]

(function () {
    // Do not guard on the login page itself.
    const path = (location.pathname || "").toLowerCase();
    if (path.endsWith("/login.html")) return;

    // 1) Check token presence first
    const token = localStorage.getItem("token");
    if (!token) {
        // remember where the user wanted to go, then send to login
        try { sessionStorage.setItem("postLoginRedirect", location.href); } catch { }
        location.href = "/login.html";
        return;
    }

    // 2) (Optional) Check token expiry locally to avoid a round-trip
    try {
        const payload = JSON.parse(atob(token.split(".")[1] || ""));
        const now = Math.floor(Date.now() / 1000);
        if (payload && typeof payload.exp === "number" && payload.exp <= now + 30) {
            // token about to expire / expired
            localStorage.removeItem("token");
            try { sessionStorage.setItem("postLoginRedirect", location.href); } catch { }
            location.href = "/login.html";
            return;
        }
    } catch {
        // if decode fails, fall back to server-side check below
    }

    // 3) (Optional but nice) quick server-side probe to confirm validity.
    //    Use a very cheap endpoint; if 401, bounce back to login. If not, stay.
    //    Endpoint should allow any authenticated user (e.g., dashboard overview).
    fetch("/api/dashboard/overview", {
        headers: { Authorization: `Bearer ${token}` }
    })
        .then(r => {
            if (r.status === 401) {
                localStorage.removeItem("token");
                try { sessionStorage.setItem("postLoginRedirect", location.href); } catch { }
                location.href = "/login.html";
            }
            // 403 here means you're authenticated but not authorized; let the page code show a message.
            // 200 means we're good; do nothing.
        })
        .catch(() => {
            // On network failure, do nothing — don't lock user out.
            // The page's own API calls will surface errors anyway.
        });
})();
