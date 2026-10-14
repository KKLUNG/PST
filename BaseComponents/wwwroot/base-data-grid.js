// ============================================
// BaseDataGrid：拖拉表頭調整欄位順序、調整欄寬後回報寬度、以 localStorage 記住設定
// (由 BaseDataGrid 以 JS module 載入，不需另外引用)
// ============================================

// 讀寫 localStorage (瀏覽器停用或私密模式時不保存，照常顯示)
export function load(key) {
    try { return window.localStorage.getItem(key); } catch { return null; }
}

export function save(key, value) {
    try { window.localStorage.setItem(key, value); } catch { /* 無法保存時忽略 */ }
}

export function remove(key) {
    try { window.localStorage.removeItem(key); } catch { /* 無法保存時忽略 */ }
}

// 表頭儲存格 (依畫面順序)
function headers(container) {
    const row = container.querySelector('.base-grid thead tr, .base-grid tr[data-row-index="0"], .base-grid tr');
    return row ? [...row.children].filter(c => c.matches('th, [role="columnheader"]')) : [];
}

// 欄位的最小寬度 (px)
const MIN_WIDTH = 48;

function minWidth(th) {
    return Math.max(MIN_WIDTH, parseFloat(getComputedStyle(th).minWidth) || 0);
}

function gridElement(container) {
    return container.querySelector('table.base-grid, .base-grid');
}

// 各欄實際寬度 (清單的欄位軌道；表頭內容可能超出欄位，不以表頭寬度為準)
function columnWidths(grid, list) {
    const tracks = getComputedStyle(grid).gridTemplateColumns.split(' ').map(parseFloat);
    return tracks.length === list.length && tracks.every(w => w >= 0)
        ? tracks
        : list.map(th => th.getBoundingClientRect().width);
}

// 每個表頭 (最後一欄除外) 右側加上調整欄寬的把手；最後一欄的右邊界即清單右邊界，固定不動
function addResizers(container) {
    const list = headers(container);
    list.forEach((th, index) => {
        let handle = th.querySelector(':scope > .base-grid-resizer');
        if (index === list.length - 1) {
            handle?.remove();
            return;
        }
        if (!handle) {
            handle = document.createElement('div');
            handle.className = 'base-grid-resizer';
            handle.title = '拖拉調整欄寬';
            th.appendChild(handle);
        }
    });
}

function clearMarks(container) {
    container.querySelectorAll('.base-grid-drop-before, .base-grid-drop-after, .base-grid-dragging')
        .forEach(el => el.classList.remove('base-grid-drop-before', 'base-grid-drop-after', 'base-grid-dragging'));
}

/**
 * 設定 (每次輸出後呼叫)：可移動的表頭可拖拉；拖拉放開時呼叫 .NET MoveColumn(from, to)；
 * 拖拉表頭右側邊界調整欄寬 (右邊相鄰欄跟著縮放，清單總寬固定)，放開後呼叫 .NET WidthsChanged(各欄寬度)
 */
export function attach(container, dotnet, movable) {
    if (!container) {
        return;
    }
    container._baseGrid = { dotnet, movable };
    headers(container).forEach((th, index) => {
        th.draggable = !!movable[index];
        th.classList.toggle('base-grid-movable', !!movable[index]);
    });
    addResizers(container);

    if (container._baseGridAttached) {
        return;
    }
    container._baseGridAttached = true;

    let dragFrom = -1;
    let resizing = false;

    // 調整欄寬：只改變這一欄與右邊相鄰欄 (兩欄合計不變)，各欄以比例 (fr) 排列，清單永遠填滿、右邊界不動
    container.addEventListener('pointerdown', e => {
        const handle = e.target.closest && e.target.closest('.base-grid-resizer');
        if (!handle || e.button !== 0) {
            return;
        }
        const list = headers(container);
        const index = list.indexOf(handle.parentElement);
        const grid = gridElement(container);
        if (!grid || index < 0 || index >= list.length - 1) {
            return;
        }
        e.preventDefault();
        e.stopPropagation();

        const widths = columnWidths(grid, list);
        const left = widths[index];
        const right = widths[index + 1];
        const startX = e.clientX;
        resizing = true;
        handle.classList.add('base-grid-resizing');
        handle.setPointerCapture(e.pointerId);

        // 最小寬度：表頭設定的 min-width；內容 (例如按鈕) 無法再縮小時，以實際寬度為準
        let leftMin = minWidth(list[index]);
        let rightMin = minWidth(list[index + 1]);
        const apply = dx => {
            const shift = Math.min(Math.max(dx, Math.min(0, leftMin - left)), Math.max(0, right - rightMin));
            widths[index] = left + shift;
            widths[index + 1] = right - shift;
            grid.style.gridTemplateColumns = widths.map(w => `${Math.round(w)}fr`).join(' ');
        };
        const move = ev => {
            const dx = ev.clientX - startX;
            apply(dx);
            const actual = columnWidths(grid, list);
            const actualLeft = actual[index];
            const actualRight = actual[index + 1];
            if (actualLeft > widths[index] + 0.5 || actualRight > widths[index + 1] + 0.5) {
                leftMin = Math.max(leftMin, actualLeft > widths[index] + 0.5 ? actualLeft : 0);
                rightMin = Math.max(rightMin, actualRight > widths[index + 1] + 0.5 ? actualRight : 0);
                apply(dx);
            }
        };
        const done = () => {
            handle.removeEventListener('pointermove', move);
            handle.removeEventListener('pointerup', done);
            handle.removeEventListener('pointercancel', done);
            handle.classList.remove('base-grid-resizing');
            setTimeout(() => { resizing = false; }, 0);
            // 回報實際寬度 (內容的最小寬度可能讓欄位無法再縮小)
            const actual = columnWidths(grid, headers(container));
            container._baseGrid.dotnet.invokeMethodAsync('WidthsChanged', actual);
        };
        handle.addEventListener('pointermove', move);
        handle.addEventListener('pointerup', done);
        handle.addEventListener('pointercancel', done);
    });

    container.addEventListener('dragstart', e => {
        const th = e.target.closest && e.target.closest('th, [role="columnheader"]');
        const list = headers(container);
        const index = th ? list.indexOf(th) : -1;
        if (resizing || index < 0 || !container._baseGrid.movable[index]) {
            e.preventDefault();
            return;
        }
        dragFrom = index;
        th.classList.add('base-grid-dragging');
        e.dataTransfer.effectAllowed = 'move';
        e.dataTransfer.setData('text/plain', String(index));
    });

    container.addEventListener('dragover', e => {
        if (dragFrom < 0) {
            return;
        }
        const th = e.target.closest && e.target.closest('th, [role="columnheader"]');
        const index = th ? headers(container).indexOf(th) : -1;
        if (index < 0 || !container._baseGrid.movable[index]) {
            return;
        }
        e.preventDefault();
        e.dataTransfer.dropEffect = 'move';
        clearMarks(container);
        headers(container)[dragFrom]?.classList.add('base-grid-dragging');
        th.classList.add(index < dragFrom ? 'base-grid-drop-before' : 'base-grid-drop-after');
    });

    container.addEventListener('drop', e => {
        if (dragFrom < 0) {
            return;
        }
        const th = e.target.closest && e.target.closest('th, [role="columnheader"]');
        const to = th ? headers(container).indexOf(th) : -1;
        const from = dragFrom;
        dragFrom = -1;
        clearMarks(container);
        if (to >= 0 && to !== from && container._baseGrid.movable[to]) {
            e.preventDefault();
            container._baseGrid.dotnet.invokeMethodAsync('MoveColumn', from, to);
        }
    });

    container.addEventListener('dragend', () => {
        dragFrom = -1;
        clearMarks(container);
    });
}
