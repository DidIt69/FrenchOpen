(function () {
    window._pwaDeferredPrompt = null;

    if ('serviceWorker' in navigator) {
        window.addEventListener('load', function () {
            navigator.serviceWorker.register('/sw.js').catch(function () {
                // Ignore service worker registration errors in unsupported contexts (e.g., plain HTTP)
            });
        });
    }

    window.addEventListener('beforeinstallprompt', function (e) {
        e.preventDefault();
        window._pwaDeferredPrompt = e;
    });

    window.addEventListener('appinstalled', function () {
        window._pwaDeferredPrompt = null;
    });

    window.frenchOpenPwa = {
        isStandalone: function () {
            try {
                if (window.matchMedia && window.matchMedia('(display-mode: standalone)').matches) {
                    return true;
                }
                if (window.navigator && window.navigator.standalone === true) {
                    return true;
                }
            } catch (e) { }
            return false;
        },

        getPlatformHint: function () {
            var ua = (navigator.userAgent || '').toLowerCase();
            var isIos = /iphone|ipad|ipod/.test(ua) ||
                (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
            if (isIos) return 'ios';
            if (/android/.test(ua)) return 'android';
            return 'other';
        },

        promptInstall: async function () {
            var deferred = window._pwaDeferredPrompt;
            if (!deferred) {
                return 'manual';
            }
            try {
                deferred.prompt();
                var result = await deferred.userChoice;
                window._pwaDeferredPrompt = null;
                return (result && result.outcome === 'accepted') ? 'accepted' : 'dismissed';
            } catch (e) {
                return 'manual';
            }
        }
    };
})();
