(() => {
    const board = document.querySelector('[data-live-queue]');
    if (!board) return;

    let submitting = false;
    board.addEventListener('submit', event => {
        queueMicrotask(() => {
            if (!event.defaultPrevented) submitting = true;
        });
    });
    window.addEventListener('pageshow', () => { submitting = false; });
    window.setInterval(() => {
        for (const wait of board.querySelectorAll('[data-wait-since]')) {
            wait.textContent = String(Math.max(0, Math.floor((Date.now() - Number(wait.dataset.waitSince)) / 60000)));
        }

        const active = document.activeElement;
        const hasDraft = [...board.querySelectorAll('textarea, input[name="reason"]')]
            .some(input => input.value.trim().length > 0);
        if (document.hidden || submitting || hasDraft || board.querySelector('details[open]') ||
            (board.contains(active) && active.matches('a, button, input, select, textarea, summary'))) return;

        window.location.reload();
    }, 30000);
})();
