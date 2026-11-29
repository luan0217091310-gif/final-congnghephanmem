// Confirm before a destructive-looking action. Forms opt in with data-confirm="<translated message>"; an empty value means no prompt.
document.addEventListener('submit', function (event) {
    var message = event.target && event.target.getAttribute && event.target.getAttribute('data-confirm');
    if (message && !window.confirm(message)) {
        event.preventDefault();
    }
});

// Light / dark switch. The first paint is handled by the small script in the layout head; this part only reacts to clicks.
(function () {
    var root = document.documentElement;
    function current() { return root.getAttribute('data-theme') === 'dark' ? 'dark' : 'light'; }
    function label(button) {
        var text = button.getAttribute(current() === 'dark' ? 'data-label-to-light' : 'data-label-to-dark');
        if (text) { button.setAttribute('title', text); button.setAttribute('aria-label', text); }
    }
    var buttons = document.querySelectorAll('[data-theme-toggle]');
    Array.prototype.forEach.call(buttons, function (button) {
        label(button);
        button.addEventListener('click', function () {
            var next = current() === 'dark' ? 'light' : 'dark';
            root.setAttribute('data-theme', next);
            try { localStorage.setItem('sb_theme', next); } catch (e) { /* private mode: the choice just is not remembered */ }
            Array.prototype.forEach.call(buttons, label);
        });
    });
})();

(() => {
    const nav = document.querySelector('[data-topnav]');
    const toggle = nav?.querySelector('[data-topnav-toggle]');
    if (!toggle) return;

    function expand(open) {
        nav.classList.toggle('is-expanded', open);
        toggle.setAttribute('aria-expanded', String(open));
    }

    toggle.addEventListener('click', () => expand(toggle.getAttribute('aria-expanded') === 'false'));
    nav.addEventListener('keydown', event => {
        if (event.key !== 'Escape' || !nav.classList.contains('is-expanded') || event.defaultPrevented) return;
        expand(false);
        toggle.focus();
    });
})();

(function () {
    var form = document.querySelector('[data-hub-form]');
    if (!form) return;

    var capacity = form.querySelector('[data-hub-capacity]');
    var preview = form.querySelector('[data-hub-preview]');
    var status = form.querySelector('[data-hub-status]');
    var activeOrders = Number(form.dataset.activeOrders);
    var format = new Intl.NumberFormat(form.dataset.language, { style: 'percent', maximumFractionDigits: 1 });

    function update() {
        var slots = capacity.valueAsNumber;
        if (!capacity.validity.valid || !Number.isInteger(slots) || slots <= 0 || slots > 2147483647) {
            preview.textContent = '—';
            status.textContent = '';
            return;
        }

        preview.textContent = format.format(activeOrders / slots);
        if (activeOrders * 10 >= slots * 9) status.textContent = form.dataset.busy;
        else if (activeOrders * 10 < slots * 3) status.textContent = form.dataset.quiet;
        else status.textContent = form.dataset.open;
    }

    capacity.addEventListener('input', update);
    update();
})();

// Ctrl K (Cmd K on a Mac): jump to a screen by typing part of its name. The list is the navigation links already on the page,
// so a new menu entry is found without editing this file. Typing ignores letter case and Vietnamese accents ("giao" finds "Giao hàng").
(function () {
    var palette = document.getElementById('sbPalette');
    if (!palette) { return; }
    var input = document.getElementById('sbPaletteInput');
    var list = document.getElementById('sbPaletteList');
    var empty = document.getElementById('sbPaletteEmpty');
    var items = [];
    var shown = [];
    var active = 0;
    var opener = null;

    function fold(text) {
        return text.normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'd').toLowerCase();
    }

    function collect() {
        var seen = {};
        items = [];
        Array.prototype.forEach.call(document.querySelectorAll('a.sb-nav-link, a.sb-toplink'), function (link) {
            var href = link.getAttribute('href');
            var text = (link.textContent || '').replace(/\s+/g, ' ').trim();
            if (!href || !text || seen[href]) { return; }
            seen[href] = true;
            items.push({ text: text, href: href, key: fold(text) });
        });
    }

    function mark() {
        Array.prototype.forEach.call(list.children, function (row, index) {
            var on = index === active;
            row.classList.toggle('active', on);
            row.setAttribute('aria-selected', on ? 'true' : 'false');
            if (on) {
                input.setAttribute('aria-activedescendant', row.id);
                if (row.scrollIntoView) { row.scrollIntoView({ block: 'nearest' }); }
            }
        });
    }

    function go(index) {
        if (shown[index]) { window.location.href = shown[index].href; }
    }

    function render() {
        var query = fold(input.value.trim());
        shown = items.filter(function (item) { return item.key.indexOf(query) !== -1; });
        active = 0;
        list.innerHTML = '';
        shown.forEach(function (item, index) {
            var row = document.createElement('li');
            row.id = 'sbPaletteItem' + index;
            row.className = 'sb-palette__item';
            row.setAttribute('role', 'option');
            row.textContent = item.text;               // text, never markup
            row.addEventListener('click', function () { go(index); });
            list.appendChild(row);
        });
        empty.hidden = shown.length > 0;
        mark();
    }

    function open() {
        collect();
        opener = document.activeElement;
        palette.hidden = false;
        document.body.classList.add('sb-palette-open');
        input.value = '';
        render();
        input.focus();
    }

    function close() {
        palette.hidden = true;
        document.body.classList.remove('sb-palette-open');
        if (opener && opener.focus) { opener.focus(); }
    }

    document.addEventListener('keydown', function (event) {
        if ((event.ctrlKey || event.metaKey) && event.key && event.key.toLowerCase() === 'k') {
            event.preventDefault();
            if (palette.hidden) { open(); } else { close(); }
            return;
        }
        if (palette.hidden) { return; }
        if (event.key === 'Escape') { event.preventDefault(); close(); }
        else if (event.key === 'ArrowDown') { event.preventDefault(); if (shown.length) { active = (active + 1) % shown.length; mark(); } }
        else if (event.key === 'ArrowUp') { event.preventDefault(); if (shown.length) { active = (active - 1 + shown.length) % shown.length; mark(); } }
        else if (event.key === 'Enter' && document.activeElement === input) { event.preventDefault(); go(active); }
        else if (event.key === 'Tab') {                // keep the keyboard focus inside the dialog
            var closeButton = palette.querySelector('[data-palette-close]');
            var order = [input, closeButton];
            var at = order.indexOf(document.activeElement);
            event.preventDefault();
            order[(at + (event.shiftKey ? order.length - 1 : 1)) % order.length].focus();
        }
    });

    input.addEventListener('input', render);
    palette.addEventListener('mousedown', function (event) { if (event.target === palette) { close(); } });
    Array.prototype.forEach.call(document.querySelectorAll('[data-palette-open]'), function (button) { button.addEventListener('click', open); });
    Array.prototype.forEach.call(document.querySelectorAll('[data-palette-close]'), function (button) { button.addEventListener('click', close); });
})();
