// Keep the responsive card layout and scroll height intact while mounting only
// the expensive slot grids in and near the dialog's scrollport.
export function observe(host, dotNet) {
    const cards = [...host.querySelectorAll('[data-box-index]')];
    const root = host.closest('.mud-dialog-content');
    if (!root || typeof IntersectionObserver === 'undefined') {
        void dotNet.invokeMethodAsync('SetVisibleBoxes', cards.map(card => Number(card.dataset.boxIndex)));
        return { dispose() {} };
    }

    const visible = new Set();
    let mounted = new Set();
    let dragSource;
    let frame = 0;
    let updating = false;
    let disposed = false;

    function publish() {
        if (disposed || frame || updating) return;
        frame = requestAnimationFrame(async () => {
            frame = 0;
            const next = new Set([...mounted].filter(index => visible.has(index) || index === dragSource));
            const entering = [...visible].filter(index => !next.has(index));
            if (entering.length === 0 && next.size === mounted.size) return;

            // Hydrate one box per frame. Fast scrolling can expose several rows
            // at once; building them all in one update stalls input and painting.
            if (entering.length > 0) {
                const viewport = root.getBoundingClientRect();
                const nearest = entering.map(index => {
                    const rect = cards[index].getBoundingClientRect();
                    return { index, distance: Math.max(viewport.top - rect.bottom, rect.top - viewport.bottom, 0) };
                }).sort((a, b) => a.distance - b.distance || a.index - b.index)[0];
                next.add(nearest.index);
            }

            updating = true;
            try {
                await dotNet.invokeMethodAsync('SetVisibleBoxes', [...next]);
                mounted = next;
            } catch (error) {
                if (!disposed) console.error('Could not update visible Pokémon boxes.', error);
                return;
            } finally {
                updating = false;
            }
            // Re-read visibility on the next frame so we don't finish rendering
            // boxes the user has already scrolled past.
            publish();
        });
    }

    const intersection = new IntersectionObserver(entries => {
        for (const { target, isIntersecting } of entries) {
            const index = Number(target.dataset.boxIndex);
            if (isIntersecting) visible.add(index);
            else visible.delete(index);
        }
        publish();
    }, { root, rootMargin: '300px 0px' });

    function startDrag(event) {
        const card = event.target.closest('[data-box-index]');
        if (!card) return;
        // A native drag can continue while the source box is scrolled away.
        // Keep its DOM node alive until the browser finishes the drag.
        dragSource = Number(card.dataset.boxIndex);
    }

    function endDrag() {
        if (dragSource === undefined) return;
        dragSource = undefined;
        publish();
    }

    for (const card of cards) intersection.observe(card);
    host.addEventListener('dragstart', startDrag, true);
    document.addEventListener('dragend', endDrag, true);
    document.addEventListener('drop', endDrag, true);
    // Dragging a file out to the OS can suppress dragend on Chromium.
    document.addEventListener('pointerdown', endDrag, true);

    return {
        dispose() {
            disposed = true;
            cancelAnimationFrame(frame);
            intersection.disconnect();
            host.removeEventListener('dragstart', startDrag, true);
            document.removeEventListener('dragend', endDrag, true);
            document.removeEventListener('drop', endDrag, true);
            document.removeEventListener('pointerdown', endDrag, true);
        }
    };
}
