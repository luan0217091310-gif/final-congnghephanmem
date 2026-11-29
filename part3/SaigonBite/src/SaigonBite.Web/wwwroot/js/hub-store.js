(() => {
    const store = document.querySelector('[data-store]');
    if (!store) return;
    const dishes = [...store.querySelectorAll('[data-dish]')];
    const rows = store.querySelector('[data-basket-lines]');
    const checkout = store.querySelector('[data-basket-checkout]');
    const baseUrl = checkout?.getAttribute('href');
    const search = document.querySelector('[data-store-search]');
    const headerCount = document.querySelector('[data-basket-header-count]');
    const quantities = new Map();
    const format = new Intl.NumberFormat(store.dataset.lang === 'vi' ? 'vi-VN' : 'en-US', {
        maximumFractionDigits: 1
    });
    const money = value => format.format(value) + ' ' + store.dataset.currency;
    const categories = [...store.querySelectorAll('[data-category]')];
    let activeCategory = '';

    categories.forEach(button => button.addEventListener('click', () => {
        categories.forEach(tab => tab.setAttribute('aria-pressed', String(tab === button)));
        activeCategory = button.dataset.category;
        filter();
    }));
    const normalize = text => text.toLowerCase().normalize('NFD').replace(/\p{Diacritic}/gu, '').replace(/đ/g, 'd');
    function filter() {
        const query = normalize(search?.value.trim() || '');
        for (const dish of dishes) {
            dish.hidden = Boolean((activeCategory && dish.dataset.group !== activeCategory) ||
                (query && !normalize(dish.dataset.search + ' ' + dish.textContent).includes(query)));
        }
        const count = dishes.filter(dish => !dish.hidden).length;
        store.querySelector('[data-dish-count]').textContent = count + ' ' + store.dataset.dishes;
        store.querySelector('[data-store-no-results]').hidden = count > 0 || dishes.length === 0;
    }
    search?.addEventListener('input', filter);

    function refresh() {
        let subtotal = 0;
        let count = 0;
        const url = new URL(baseUrl, location.href);
        rows.replaceChildren();
        for (const dish of dishes) {
            const id = dish.dataset.id;
            const quantity = quantities.get(id) || 0;
            const counter = dish.querySelector('[data-count]');
            const add = dish.querySelector('[data-plus]');
            const remove = dish.querySelector('[data-minus]');
            counter.textContent = quantity;
            counter.hidden = remove.hidden = quantity === 0;
            add.disabled = quantity >= 20 || (quantity === 0 && quantities.size >= 30);
            if (!quantity) continue;
            const amount = Number(dish.dataset.price) * quantity;
            subtotal += amount;
            count += quantity;
            url.searchParams.set('items[' + id + ']', quantity);
            const row = document.createElement('li');
            const photo = dish.querySelector('.sb-store-thumb[src]');
            if (photo) {
                const thumbnail = document.createElement('img');
                thumbnail.src = photo.src;
                thumbnail.alt = '';
                thumbnail.width = thumbnail.height = 40;
                row.append(thumbnail);
            }
            const name = document.createElement('span');
            const cost = document.createElement('strong');
            name.textContent = quantity + ' × ' + dish.dataset.name;
            cost.textContent = money(amount);
            row.append(name, cost);
            rows.append(row);
        }
        const discount = subtotal * Number(store.dataset.quiet);
        store.querySelector('[data-basket-empty]').hidden = count > 0;
        store.querySelector('[data-basket-count]').textContent = count + ' ' + store.dataset.unit;
        if (headerCount) headerCount.textContent = count;
        store.querySelector('[data-basket-subtotal]').textContent = money(subtotal);
        const discountLabel = store.querySelector('[data-basket-discount]');
        if (discountLabel) discountLabel.textContent = money(-discount);
        const total = store.querySelector('[data-basket-total]');
        total.hidden = count === 0;
        total.textContent = '· ' + money(subtotal - discount);
        checkout.href = url.pathname + url.search;
    }

    if (!checkout) return;
    for (const dish of dishes) {
        for (const [selector, change] of [['[data-plus]', 1], ['[data-minus]', -1]]) {
            dish.querySelector(selector).addEventListener('click', () => {
                const id = dish.dataset.id;
                const quantity = (quantities.get(id) || 0) + change;
                if (quantity > 0) quantities.set(id, quantity);
                else quantities.delete(id);
                refresh();
            });
        }
    }
})();
