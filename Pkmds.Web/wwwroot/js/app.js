// Detect embedded host mode from the URL query string. This runs before Blazor
// boots, so we can't ask IHostService — plain JS only. Mirrors the parsing in
// Pkmds.Rcl/Services/HostService.cs (case-insensitive key, empty value treated
// as not embedded). Skipping SW registration in embed contexts avoids caching
// app shell assets inside a host-bundled WKWebView, which would compete with
// the host's bundle and make host-bundled updates invisible.
function pkmdsIsEmbedded() {
    try {
        const params = new URLSearchParams(window.location.search);
        for (const [key, value] of params.entries()) {
            if (key.toLowerCase() === 'host' && value && value.trim()) {
                return true;
            }
        }
    } catch (e) {
        // URLSearchParams unavailable or malformed query — fall back to standalone behaviour.
    }
    return false;
}

function notifyUpdateAvailable() {
    window._pkmdsUpdateWaiting = true;
    window.dispatchEvent(new CustomEvent('updateAvailable'));
}

function isBenignServiceWorkerUpdateError(error) {
    return error.name === 'InvalidStateError'
        || (error.message && error.message.includes('newestWorker is null'));
}

function isMissingNewestWorkerRegistration(registration) {
    return !registration.installing && !registration.waiting && !registration.active;
}

function shouldRepairServiceWorkerRegistration(error, registration) {
    return isBenignServiceWorkerUpdateError(error)
        || isMissingNewestWorkerRegistration(registration)
        || (error.name === 'TypeError'
            && error.message
            && error.message.includes('ServiceWorker')
            && error.message.includes('Not found'));
}

// Service worker registration
if (pkmdsIsEmbedded()) {
    console.info('Service worker registration skipped: embedded host mode.');
    window._swRegistrationPromise = Promise.resolve(null);
} else if ('serviceWorker' in navigator) {
    // Identify the controller that served this document once, before checking
    // for updates. A controllerchange can leave an older editor running here.
    // An uncontrolled first visit will be identified on its next navigation.
    try {
        navigator.serviceWorker.controller?.postMessage({type: 'PKMDS_DOCUMENT_LOADED'});
    } catch (error) {
        console.warn('Could not record the offline app version.', error);
    }
    window._swRegistrationPromise = navigator.serviceWorker.register('service-worker.js', {updateViaCache: 'none'}).then(registration => {
        console.info('Service worker registered, scope:', registration.scope);
        if (registration.waiting && navigator.serviceWorker.controller) {
            notifyUpdateAvailable();
        }
        setInterval(async () => {
            const currentRegistration = await window._swRegistrationPromise;
            if (!currentRegistration) return;

            currentRegistration.update().catch(err => {
                // A manual check repairs this state and updates the shared promise.
                if (!isBenignServiceWorkerUpdateError(err)) {
                    console.warn('Periodic registration.update() failed:', err);
                }
            });
        }, 60 * 60 * 1000); // check for updates every hour
        registration.onupdatefound = () => {
            const installingWorker = registration.installing;
            installingWorker.onstatechange = () => {
                if (installingWorker.state === 'installed' && navigator.serviceWorker.controller) {
                    // Notify Blazor about the update
                    notifyUpdateAvailable();
                }
            };
        };
        return registration;
    }).catch(err => {
        console.error('Service worker registration failed:', err);
        return null;
    });
} else {
    console.warn('Service workers are not supported in this browser.');
    window._swRegistrationPromise = Promise.resolve(null);
}

// Embedded PoC polyfill — active only when ?host=poc.
//
// Routes PKMDS outbound messages (ready, saveExport) to the parent page via
// window.parent.postMessage, and handles inbound method calls (loadSave,
// requestExport) arriving as postMessages from the parent.
//
// This makes the standalone tools/embedded-host-poc/index.html page work
// cross-origin without requiring same-origin iframe access or Xcode.
// All other host values and standalone mode are completely unaffected.
(function () {
    var params;
    try { params = new URLSearchParams(window.location.search); } catch (e) { return; }
    if (params.get('host') !== 'poc') return;

    // Polyfill window.webkit.messageHandlers.pkmds to route outbound messages
    // to the parent page. host.js reads window.webkit at call time (not at
    // definition time), so this is safe to set even after host.js has loaded.
    window.webkit = window.webkit || {};
    window.webkit.messageHandlers = window.webkit.messageHandlers || {};
    window.webkit.messageHandlers.pkmds = {
        postMessage: function (msg) {
            window.parent.postMessage(msg, '*');
        }
    };

    // Handle inbound method calls from the parent page.
    // Protocol: parent sends { type: 'pkmds-host-call', method, args, id }
    //           iframe responds { type: 'pkmds-host-result', id, result }
    // The parent should only call loadSave / requestExport after receiving the
    // 'ready' outbound message, at which point window.PKMDS.host is available.
    window.addEventListener('message', function (event) {
        var data = event.data;
        if (!data || data.type !== 'pkmds-host-call') return;
        var method = data.method;
        var args = data.args || [];
        var id = data.id;
        var src = event.source || window.parent;
        Promise.resolve()
            .then(function () { return window.PKMDS.host[method].apply(window.PKMDS.host, args); })
            .then(function (result) { src.postMessage({ type: 'pkmds-host-result', id: id, result: result }, '*'); })
            .catch(function (err) { src.postMessage({ type: 'pkmds-host-result', id: id, result: false, error: String(err) }, '*'); });
    });
})();

// Bench page helper — called from Benchmark.razor instead of eval to avoid unsafe-eval.
window.pkmdsGetUserAgent = () => navigator.userAgent;

// Listen for update events and forward to Blazor
window.addUpdateListener = () => {
    window.addEventListener('updateAvailable', () => {
        window._pkmdsUpdateWaiting = false;
        DotNet.invokeMethodAsync('Pkmds.Web', 'ShowUpdateMessage');
    });
    if (window._pkmdsUpdateWaiting) {
        window._pkmdsUpdateWaiting = false;
        DotNet.invokeMethodAsync('Pkmds.Web', 'ShowUpdateMessage');
    }
};

// Apply a downloaded update. The worker waits until this explicit handoff, then claims the
// current page; controllerchange tells us it is safe to reload under the new version.
window.applyUpdate = async () => {
    const registration = await window._swRegistrationPromise;
    if (!registration) {
        window.location.reload();
        return;
    }

    if (registration.waiting) {
        const controllerChanged = new Promise(resolve => {
            navigator.serviceWorker.addEventListener('controllerchange', resolve, {once: true});
        });
        registration.waiting.postMessage({type: 'SKIP_WAITING'});
        await Promise.race([
            controllerChanged,
            new Promise(resolve => setTimeout(resolve, 3000)),
        ]);
    }

    window.location.reload();
};

// Proactively check for a service worker update.
// Returns: 'found' (update ready), 'none' (up to date), 'no-sw' (SW unavailable), 'error' (check/install failed)
window.checkForUpdates = async () => {
    let registration = await window._swRegistrationPromise;
    if (!registration) return 'no-sw';

    // A waiting worker was already downloaded but not yet activated — notify immediately.
    if (registration.waiting) {
        notifyUpdateAvailable();
        return 'found';
    }

    // Subscribe BEFORE calling update(): browsers populate registration.installing and fire
    // 'updatefound' asynchronously, often a task or two AFTER the update() promise resolves —
    // especially on slower mobile devices. Checking registration.installing immediately after
    // update() can therefore miss a real update, making this function return 'none' ("You're
    // up to date") moments before the global onupdatefound handler announces "An update is
    // available" — two contradictory snackbars for the same check (issue seen mostly on mobile).
    let signalUpdateFound;
    let repairedRegistration = false;
    const updateFoundPromise = new Promise(resolve => { signalUpdateFound = resolve; });
    registration.addEventListener('updatefound', signalUpdateFound);

    try {
        try {
            await registration.update();
        } catch (err) {
            // Safari reports this empty-registration state as InvalidStateError
            // ("newestWorker is null"), while Chromium may report TypeError ("Not found").
            // Use the registration's actual slots so both can take the same repair path.
            if (!shouldRepairServiceWorkerRegistration(err, registration)) {
                console.warn('Manual update check failed:', err);
                return 'error';
            }

            // InvalidStateError means this registration has no installing, waiting, or active
            // worker. It does not mean the open page is current. Re-registering the same script
            // and scope repairs that state and also performs the update check, so a stale tab can
            // still discover a deployment that happened while it remained open.
            registration.removeEventListener('updatefound', signalUpdateFound);
            try {
                repairedRegistration = true;
                registration = await navigator.serviceWorker.register(
                    'service-worker.js',
                    {updateViaCache: 'none'});
                window._swRegistrationPromise = Promise.resolve(registration);
                registration.addEventListener('updatefound', signalUpdateFound);
            } catch (repairError) {
                console.warn('Manual service worker registration repair failed:', repairError);
                return 'error';
            }
        }

        // No new worker visible yet — give the async 'updatefound' event a grace window
        // before declaring "up to date". The persistent "Checking for updates…" snackbar
        // covers this delay, so the up-to-date case just resolves ~1.5s later.
        if (!registration.installing && !registration.waiting) {
            await Promise.race([
                updateFoundPromise,
                new Promise(resolve => setTimeout(resolve, 1500)),
            ]);
        }

        // A fast install may have already moved the new worker to the waiting slot.
        if (registration.waiting) {
            notifyUpdateAvailable();
            return 'found';
        }

        const installing = registration.installing;
        if (!installing) {
            // The repaired worker may have installed and activated before register() resolved.
            // This page is still uncontrolled by it, so offer the same deliberate reload as a
            // waiting update instead of claiming the stale page is current.
            if (repairedRegistration) {
                notifyUpdateAvailable();
                return 'found';
            }

            return 'none';
        }

        // New SW is installing — wait for it to fully succeed or fail before returning.
        // This prevents a silent no-feedback state when the install errors (e.g. SRI hash mismatch
        // during a fresh deployment before CDN has fully propagated the new asset files).
        return await new Promise((resolve) => {
            const timeoutId = setTimeout(() => resolve('error'), 30000);
            installing.addEventListener('statechange', function () {
                if (installing.state === 'installed') {
                    clearTimeout(timeoutId);
                    // Mirror the controller check in the global onupdatefound handler: with no
                    // controller this is the page's very first SW install, not an update.
                    if (navigator.serviceWorker.controller || repairedRegistration) {
                        notifyUpdateAvailable();
                        resolve('found');
                    } else {
                        resolve('none');
                    }
                } else if (installing.state === 'redundant') {
                    clearTimeout(timeoutId);
                    resolve('error');
                }
            });
        });
    } finally {
        registration.removeEventListener('updatefound', signalUpdateFound);
    }
};
