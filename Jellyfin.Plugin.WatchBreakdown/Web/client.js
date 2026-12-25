(function () {
    'use strict';

    if (window.__jfWatchBreakdownInitialized) {
        return;
    }
    window.__jfWatchBreakdownInitialized = true;

    var STORAGE_KEY = 'jfWatchBreakdown_pendingItemId';
    var MENU_ITEM_CLASS = 'jf-watch-breakdown-menu-item';

    var ITEM_MENU_DATA_IDS = {
        edit: true,
        editimages: true,
        editsubtitles: true,
        identify: true,
        info: true,
        refresh: true,
        delete: true,
        addtocollection: true,
        addtoplaylist: true,
        copytoclipboard: true,
        download: true,
        playallfromhere: true
    };

    var UNSUPPORTED_TYPES = {
        Audio: true,
        MusicAlbum: true,
        MusicArtist: true,
        Person: true,
        Photo: true,
        PhotoAlbum: true,
        Book: true,
        AudioBook: true,
        Playlist: true,
        CollectionFolder: true,
        UserView: true,
        Channel: true,
        LiveTvChannel: true,
        LiveTvProgram: true,
        BoxSet: true,
        Folder: true,
        Genre: true,
        MusicGenre: true,
        Studio: true,
        Year: true
    };

    var config = window.__jfWatchBreakdownConfig || {
        enabled: true,
        menuLabel: 'Watch Breakdown',
        pageName: 'WatchBreakdown'
    };

    if (!config.enabled) {
        return;
    }

    var adminCheckState = {
        userId: null,
        isAdmin: false,
        pending: null
    };

    var lastMenuContext = {
        itemId: null,
        itemType: null,
        capturedAt: 0
    };

    function getApiClient() {
        return window.ApiClient || null;
    }

    function ensureAdminStatus() {
        var api = getApiClient();
        if (!api || typeof api.getCurrentUserId !== 'function' || typeof api.getCurrentUser !== 'function') {
            return Promise.resolve(false);
        }

        var currentUserId = null;
        try {
            currentUserId = api.getCurrentUserId();
        } catch (_err) {
            return Promise.resolve(false);
        }

        if (!currentUserId) {
            adminCheckState.userId = null;
            adminCheckState.isAdmin = false;
            return Promise.resolve(false);
        }

        if (adminCheckState.userId === currentUserId && !adminCheckState.pending) {
            return Promise.resolve(adminCheckState.isAdmin);
        }

        if (adminCheckState.pending && adminCheckState.userId === currentUserId) {
            return adminCheckState.pending;
        }

        adminCheckState.userId = currentUserId;
        adminCheckState.pending = api.getCurrentUser()
            .then(function (user) {
                var isAdmin = !!(user && user.Policy && user.Policy.IsAdministrator);
                adminCheckState.isAdmin = isAdmin;
                adminCheckState.pending = null;
                return isAdmin;
            })
            .catch(function () {
                adminCheckState.isAdmin = false;
                adminCheckState.pending = null;
                return false;
            });

        return adminCheckState.pending;
    }

    function isLikelyGuid(value) {
        if (!value || typeof value !== 'string') {
            return false;
        }
        return /^[0-9a-fA-F]{32}$/.test(value) ||
            /^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/.test(value);
    }

    function getDetailPageItemId() {
        var combined = (window.location.hash || '') + '&' + (window.location.search || '');
        var match = combined.match(/[?&#]id=([0-9a-fA-F-]{32,36})/i);
        if (match && isLikelyGuid(match[1])) {
            return match[1];
        }
        return null;
    }

    function extractContextFromElement(target) {
        if (!target || typeof target.closest !== 'function') {
            return null;
        }

        // Ignore clicks already inside an open actionSheet.
        if (target.closest('.actionSheet, .actionSheetContent')) {
            return null;
        }

        var elWithId = target.closest('[data-id]');
        if (elWithId) {
            var candidateId = elWithId.getAttribute('data-id');
            if (isLikelyGuid(candidateId)) {
                var typeEl = elWithId.hasAttribute('data-type')
                    ? elWithId
                    : elWithId.closest('[data-type]');
                var candidateType = typeEl ? typeEl.getAttribute('data-type') : null;
                return { itemId: candidateId, itemType: candidateType };
            }
        }

        // On item details pages, the More button often doesn't carry data-id on its parent.
        var moreBtn = target.closest('[data-action="menu"], .btnMoreCommands, .btnItemMenu, .cardOverlayButton');
        if (moreBtn) {
            var detailId = getDetailPageItemId();
            if (detailId) {
                return { itemId: detailId, itemType: null };
            }
        }

        return null;
    }

    function recordContext(event) {
        if (!event || !event.target) {
            return;
        }

        var isRightClick = event.type === 'contextmenu';
        var isMenuTrigger = !!(
            event.target.closest &&
            event.target.closest('[data-action="menu"], .btnMoreCommands, .btnItemMenu, .cardOverlayButton')
        );

        if (!isRightClick && !isMenuTrigger) {
            return;
        }

        var extracted = extractContextFromElement(event.target);
        if (extracted && extracted.itemId) {
            lastMenuContext = {
                itemId: extracted.itemId,
                itemType: extracted.itemType,
                capturedAt: Date.now()
            };
        }
    }

    function isMediaItemActionSheet(sheet) {
        var buttons = sheet.querySelectorAll('button.actionSheetMenuItem[data-id]');
        for (var i = 0; i < buttons.length; i++) {
            var id = buttons[i].getAttribute('data-id');
            if (id && ITEM_MENU_DATA_IDS[id.toLowerCase()]) {
                return true;
            }
        }
        return false;
    }

    function resolveActiveContext() {
        var now = Date.now();
        if (lastMenuContext.itemId && (now - lastMenuContext.capturedAt) < 5000) {
            return lastMenuContext;
        }

        var detailId = getDetailPageItemId();
        if (detailId) {
            return { itemId: detailId, itemType: null, capturedAt: now };
        }

        return null;
    }

    function closeActionSheet(sheet) {
        try {
            var cancelBtn = sheet.querySelector('.btnActionSheetCancel');
            if (cancelBtn) {
                cancelBtn.click();
                return;
            }

            var backdrop = document.querySelector('.dialogBackdropOpened');
            if (backdrop) {
                backdrop.click();
                return;
            }

            document.dispatchEvent(new KeyboardEvent('keydown', {
                key: 'Escape',
                code: 'Escape',
                keyCode: 27,
                which: 27,
                bubbles: true
            }));
        } catch (_err) {
            // Safe fallback: navigation will replace view anyway.
        }
    }

    function navigateToBreakdown(itemId) {
        try {
            window.sessionStorage.setItem(STORAGE_KEY, itemId);
        } catch (_err) {
            // Ignore private-mode storage restrictions.
        }

        var targetRoute = 'configurationpage?name=' +
            encodeURIComponent(config.pageName || 'WatchBreakdown') +
            '&itemId=' + encodeURIComponent(itemId);

        if (window.Dashboard && typeof window.Dashboard.navigate === 'function') {
            window.Dashboard.navigate(targetRoute);
        } else {
            window.location.hash = '#/' + targetRoute;
        }
    }

    function buildNativeMenuButton(sheet, itemId) {
        var templateBtn =
            sheet.querySelector('button.actionSheetMenuItem[data-id="info"]') ||
            sheet.querySelector('button.actionSheetMenuItem[data-id="edit"]') ||
            sheet.querySelector('button.actionSheetMenuItem[data-id="refresh"]') ||
            sheet.querySelector('button.actionSheetMenuItem');

        var btn;
        if (templateBtn) {
            btn = templateBtn.cloneNode(true);
            btn.classList.add(MENU_ITEM_CLASS);
            btn.setAttribute('data-id', 'watchbreakdown');
            btn.removeAttribute('id');

            var iconEl = btn.querySelector('.material-icons, .listItemIcon, .actionsheetMenuItemIcon');
            if (iconEl) {
                // Jellyfin Web uses icon names either as a CSS class (.material-icons.info) or text content.
                var hasTextIcon = iconEl.textContent && iconEl.textContent.trim().length > 0;
                var classes = Array.prototype.slice.call(iconEl.classList);
                var keepPrefixes = ['actionsheet', 'listItem', 'material-icons', 'md-icon'];
                for (var i = 0; i < classes.length; i++) {
                    var cls = classes[i];
                    var keep = false;
                    for (var k = 0; k < keepPrefixes.length; k++) {
                        if (cls.indexOf(keepPrefixes[k]) === 0) {
                            keep = true;
                            break;
                        }
                    }
                    if (!keep) {
                        iconEl.classList.remove(cls);
                    }
                }
                if (hasTextIcon) {
                    iconEl.textContent = 'visibility';
                } else {
                    iconEl.classList.add('visibility');
                    iconEl.textContent = '';
                }
            }

            var textEl = btn.querySelector('.actionSheetItemText, .listItemBodyText, .listItemBody');
            if (textEl) {
                textEl.textContent = config.menuLabel || 'Watch Breakdown';
            }
        } else {
            btn = document.createElement('button');
            btn.type = 'button';
            btn.setAttribute('is', 'emby-button');
            btn.className = 'listItem listItem-button actionSheetMenuItem emby-button ' + MENU_ITEM_CLASS;
            btn.setAttribute('data-id', 'watchbreakdown');

            var icon = document.createElement('span');
            icon.className = 'actionsheetMenuItemIcon listItemIcon listItemIcon-transparent material-icons visibility';
            icon.setAttribute('aria-hidden', 'true');

            var body = document.createElement('div');
            body.className = 'listItemBody actionsheetListItemBody';

            var text = document.createElement('div');
            text.className = 'listItemBodyText actionSheetItemText';
            text.textContent = config.menuLabel || 'Watch Breakdown';

            body.appendChild(text);
            btn.appendChild(icon);
            btn.appendChild(body);
        }

        btn.addEventListener('click', function (e) {
            e.preventDefault();
            e.stopPropagation();
            closeActionSheet(sheet);
            window.setTimeout(function () {
                navigateToBreakdown(itemId);
            }, 40);
        });

        return btn;
    }

    function tryInjectIntoActionSheet(sheet) {
        if (!sheet || sheet.querySelector('.' + MENU_ITEM_CLASS)) {
            return;
        }

        if (!isMediaItemActionSheet(sheet)) {
            return;
        }

        var ctx = resolveActiveContext();
        if (!ctx || !ctx.itemId) {
            return;
        }

        if (ctx.itemType && UNSUPPORTED_TYPES[ctx.itemType]) {
            return;
        }

        ensureAdminStatus().then(function (isAdmin) {
            if (!isAdmin || !document.body.contains(sheet) || sheet.querySelector('.' + MENU_ITEM_CLASS)) {
                return;
            }

            var btn = buildNativeMenuButton(sheet, ctx.itemId);
            var anchor =
                sheet.querySelector('button.actionSheetMenuItem[data-id="info"]') ||
                sheet.querySelector('button.actionSheetMenuItem[data-id="refresh"]') ||
                sheet.querySelector('button.actionSheetMenuItem[data-id="edit"]');

            if (anchor && anchor.parentNode) {
                anchor.parentNode.insertBefore(btn, anchor.nextSibling);
            } else {
                var scroller = sheet.querySelector('.actionSheetScroller, .actionSheetContent');
                if (scroller) {
                    scroller.appendChild(btn);
                }
            }
        });
    }

    function scanForActionSheets(root) {
        if (!root || root.nodeType !== 1) {
            return;
        }

        if (root.matches && root.matches('.actionSheet, .actionSheetContent')) {
            var sheet = root.closest('.actionSheet') || root;
            tryInjectIntoActionSheet(sheet);
            return;
        }

        if (root.querySelectorAll) {
            var sheets = root.querySelectorAll('.actionSheet');
            for (var i = 0; i < sheets.length; i++) {
                tryInjectIntoActionSheet(sheets[i]);
            }
        }
    }

    // Capture context before Jellyfin opens its menu.
    document.addEventListener('pointerdown', recordContext, true);
    document.addEventListener('mousedown', recordContext, true);
    document.addEventListener('click', recordContext, true);
    document.addEventListener('contextmenu', recordContext, true);

    var observer = new MutationObserver(function (mutations) {
        for (var i = 0; i < mutations.length; i++) {
            var m = mutations[i];
            if (m.type === 'childList') {
                for (var j = 0; j < m.addedNodes.length; j++) {
                    scanForActionSheets(m.addedNodes[j]);
                }
            } else if (m.type === 'attributes' && m.target) {
                scanForActionSheets(m.target);
            }
        }
    });

    function startObserver() {
        if (!document.body) {
            window.setTimeout(startObserver, 100);
            return;
        }
        observer.observe(document.body, {
            childList: true,
            subtree: true,
            attributes: true,
            attributeFilter: ['class']
        });
        ensureAdminStatus();
    }

    startObserver();
})();
