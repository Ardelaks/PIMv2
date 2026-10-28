/**
 * PIM (Product Information Management) - Razor Pages + Bootstrap 5 Explorer & Previewer
 */

let currentDirectoryData = null;
let currentItems = [];
let selectedIndex = -1;
let currentSelectedPath = null;
let currentWorkbook = null;
let activeMediaObjectUrl = null;
let previewAbortController = null;
let oracleSearchAbortController = null;
let sortAsc = true;

function sanitizeOrFail(html, opts = {}) {
    if (typeof DOMPurify === 'undefined' || !DOMPurify.isSupported) {
        throw new Error('Biblioteka sanityzacji HTML (DOMPurify) jest niedostępna.');
    }
    return DOMPurify.sanitize(html, opts);
}

function escapeHtml(str) {
    if (str === null || str === undefined) return '';
    return String(str)
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');
}

async function apiFetch(url, options = {}) {
    const fetchOptions = { ...options, credentials: 'same-origin' };
    const method = (fetchOptions.method || 'GET').toUpperCase();

    if (['POST', 'PUT', 'PATCH', 'DELETE'].includes(method)) {
        fetchOptions.headers = { ...(fetchOptions.headers || {}), 'X-Requested-With': 'pim' };
    }

    const res = await fetch(url, fetchOptions);
    if (res.status === 401) {
        window.location.href = '/Account/Login';
        throw new Error('Sesja wygasła.');
    }
    return res;
}

function showToast(message, type = 'info') {
    const container = document.getElementById('toast-container');
    if (!container) return;

    const bg = type === 'error' ? 'text-bg-danger' : type === 'warning' ? 'text-bg-warning' : 'text-bg-primary';
    const toastEl = document.createElement('div');
    toastEl.className = `toast align-items-center ${bg} border-0`;
    toastEl.setAttribute('role', 'alert');

    const bodyWrapper = document.createElement('div');
    bodyWrapper.className = 'd-flex';

    const body = document.createElement('div');
    body.className = 'toast-body small';
    body.textContent = message;

    const closeBtn = document.createElement('button');
    closeBtn.type = 'button';
    closeBtn.className = 'btn-close btn-close-white me-2 m-auto';
    closeBtn.setAttribute('data-bs-dismiss', 'toast');

    bodyWrapper.appendChild(body);
    bodyWrapper.appendChild(closeBtn);
    toastEl.appendChild(bodyWrapper);
    container.appendChild(toastEl);

    const toast = new bootstrap.Toast(toastEl, { delay: 4000 });
    toastEl.addEventListener('hidden.bs.toast', () => toastEl.remove());
    toast.show();
}

function debounce(fn, waitMs) {
    let timer;
    return (...args) => {
        clearTimeout(timer);
        timer = setTimeout(() => fn(...args), waitMs);
    };
}

function isAtRootDirectory() {
    const p = currentDirectoryData?.currentPath || '\\';
    return p === '\\' || p === '/' || p === '';
}

function updateNavigationButtons() {
    const btnUp = document.getElementById('btn-up');
    if (btnUp) {
        btnUp.disabled = isAtRootDirectory();
    }
}

async function loadDirectory(path = '\\') {
    const status = document.getElementById('list-status');
    if (status) status.textContent = 'Ładowanie...';

    try {
        const res = await apiFetch(`/api/fs/ls?path=${encodeURIComponent(path)}`);
        if (!res.ok) {
            if (res.status === 403) showToast('Brak uprawnień do tego katalogu.', 'warning');
            else showToast('Nie udało się załadować katalogu.', 'error');
            return;
        }

        const data = await res.json();
        currentDirectoryData = data;
        currentItems = data.items || [];
        selectedIndex = -1;
        currentSelectedPath = null;
        document.getElementById('address-input').value = data.currentPath || '\\';
        updateNavigationButtons();
        renderFileList();
        clearPreview();

        if (status) {
            status.textContent = `${data.totalDirectories} kat., ${data.totalFiles} plików`;
        }
    } catch (err) {
        if (err.name !== 'AbortError') showToast(err.message, 'error');
    }
}

function navigateUp() {
    if (isAtRootDirectory()) return;
    let parent = currentDirectoryData?.parentPath;
    if (!parent) {
        const parts = (currentDirectoryData?.currentPath || '\\').split(/[\\/]/).filter(Boolean);
        parts.pop();
        parent = parts.length ? '\\' + parts.join('\\') : '\\';
    }
    loadDirectory(parent);
}

function renderFileList() {
    const tbody = document.getElementById('file-list-body');
    if (!tbody) return;

    const sorted = [...currentItems].sort((a, b) => {
        if (a.isDirectory !== b.isDirectory) return a.isDirectory ? -1 : 1;
        return sortAsc
            ? a.name.localeCompare(b.name, 'pl')
            : b.name.localeCompare(a.name, 'pl');
    });
    currentItems = sorted;

    tbody.innerHTML = '';
    if (sorted.length === 0) {
        tbody.innerHTML = '<tr><td colspan="3" class="text-center text-secondary py-4">Brak elementów do wyświetlenia</td></tr>';
        return;
    }

    sorted.forEach((item, idx) => {
        const tr = document.createElement('tr');
        tr.className = 'file-row';
        if (idx === selectedIndex) tr.classList.add('selected');

        const icon = item.isDirectory
            ? (item.name.toUpperCase() === 'ARCHIWUM' ? 'fa-box-archive text-warning' : 'fa-folder text-warning')
            : getFileIconClass(item.extension);

        const flags = [];
        if (item.isArchived) flags.push('<span class="badge text-bg-warning">ARCH</span>');
        if (item.isAdminOnly) flags.push('<span class="badge text-bg-danger">ADMIN</span>');

        tr.innerHTML = `
            <td class="text-truncate" style="max-width: 320px;">
                <i class="fa-solid ${icon} me-2"></i>
                <span>${escapeHtml(item.name)}</span>
            </td>
            <td class="small text-secondary font-monospace">${item.isDirectory ? '&lt;DIR&gt;' : escapeHtml((item.extension || '').toUpperCase())}</td>
            <td>${flags.join(' ')}</td>
        `;

        tr.addEventListener('click', () => selectRow(idx));
        tr.addEventListener('dblclick', () => handleDoubleClick(item));
        tbody.appendChild(tr);
    });
}

function getFileIconClass(ext) {
    switch ((ext || '').toLowerCase()) {
        case 'pdf': return 'fa-file-pdf text-danger';
        case 'doc':
        case 'docx': return 'fa-file-word text-primary';
        case 'xls':
        case 'xlsx':
        case 'csv': return 'fa-file-excel text-success';
        case 'jpg':
        case 'jpeg':
        case 'png':
        case 'webp':
        case 'gif': return 'fa-file-image text-info';
        case 'mp4':
        case 'webm':
        case 'mp3': return 'fa-file-video text-purple';
        default: return 'fa-file-lines text-secondary';
    }
}

function selectRow(idx) {
    if (idx < 0 || idx >= currentItems.length) return;
    selectedIndex = idx;
    const rows = document.querySelectorAll('#file-list-body .file-row');
    rows.forEach((r, i) => r.classList.toggle('selected', i === idx));
    rows[idx]?.scrollIntoView({ block: 'nearest' });

    const item = currentItems[idx];
    if (!item) return;

    if (item.isDirectory) {
        currentSelectedPath = null;
        clearPreview();
        document.getElementById('meta-container').innerHTML = `<div class="text-light">Folder: <strong>${escapeHtml(item.name)}</strong></div>`;
        return;
    }

    currentSelectedPath = item.path;
    updatePreviewAndMeta(item);
}

function handleDoubleClick(item) {
    if (item.isDirectory) {
        selectedIndex = -1;
        loadDirectory(item.path);
    }
}

function clearPreview() {
    if (previewAbortController) {
        previewAbortController.abort();
        previewAbortController = null;
    }
    if (activeMediaObjectUrl) {
        URL.revokeObjectURL(activeMediaObjectUrl);
        activeMediaObjectUrl = null;
    }

    [
        'preview-text-container', 'preview-docx-container', 'preview-excel-container',
        'preview-image-container', 'preview-media-container', 'preview-pdf-container', 'preview-hex-container'
    ].forEach(id => document.getElementById(id)?.classList.add('d-none'));

    document.getElementById('preview-empty')?.classList.remove('d-none');
    document.getElementById('btn-download-file')?.classList.add('d-none');
    document.getElementById('preview-filename').textContent = 'Podgląd pliku';
    document.getElementById('meta-sha256').textContent = '';
}

async function updatePreviewAndMeta(item) {
    clearPreview();
    previewAbortController = new AbortController();
    const signal = previewAbortController.signal;

    document.getElementById('preview-filename').textContent = item.name;
    const downloadBtn = document.getElementById('btn-download-file');
    downloadBtn.classList.remove('d-none');
    downloadBtn.onclick = () => {
        window.location.href = `/api/fs/raw?path=${encodeURIComponent(item.path)}`;
    };

    try {
        const metaRes = await apiFetch(`/api/fs/meta?path=${encodeURIComponent(item.path)}`, { signal });
        if (signal.aborted || item.path !== currentSelectedPath) return;

        if (!metaRes.ok) {
            document.getElementById('meta-container').innerHTML = '<span class="text-danger">Plik nie istnieje na dysku lub brak dostępu.</span>';
            return;
        }

        const meta = await metaRes.json();
        if (signal.aborted || item.path !== currentSelectedPath) return;

        document.getElementById('meta-container').innerHTML = `
            <div><strong>Nazwa:</strong> ${escapeHtml(meta.name)}</div>
            <div><strong>Rozmiar:</strong> ${escapeHtml(meta.formattedSize)}</div>
            <div><strong>Modyfikacja:</strong> ${new Date(meta.dateModified).toLocaleString('pl-PL')}</div>
            <div><strong>MIME:</strong> <span class="font-monospace">${escapeHtml(meta.mimeType)}</span></div>
        `;

        const oracleBox = document.getElementById('oracle-desc-container');
        if (meta.oracleDescriptionHtml) {
            try {
                oracleBox.innerHTML = sanitizeOrFail(meta.oracleDescriptionHtml);
            } catch {
                oracleBox.innerHTML = '<div class="text-danger">Błąd podglądu opisu ERP</div>';
            }
        } else {
            oracleBox.innerHTML = '';
        }

        await renderPreviewByKind(item, meta.previewKind, signal);
    } catch (err) {
        if (err.name !== 'AbortError') {
            document.getElementById('meta-container').innerHTML = `<span class="text-danger">${escapeHtml(err.message)}</span>`;
        }
    }
}

async function renderPreviewByKind(item, kind, signal) {
    document.getElementById('preview-empty').classList.add('d-none');

    if (kind === 'text' || kind === 'json') {
        const res = await apiFetch(`/api/fs/text?path=${encodeURIComponent(item.path)}`, { signal });
        if (signal.aborted || item.path !== currentSelectedPath) return;
        const data = await res.json();
        const codeEl = document.getElementById('preview-code-block');
        codeEl.textContent = data.content || '';
        codeEl.className = kind === 'json' ? 'language-json' : 'language-plaintext';
        if (window.Prism) Prism.highlightElement(codeEl);
        document.getElementById('preview-text-container').classList.remove('d-none');
        return;
    }

    const rawUrl = `/api/fs/raw?path=${encodeURIComponent(item.path)}`;
    const rawRes = await apiFetch(rawUrl, { signal });
    if (signal.aborted || item.path !== currentSelectedPath) return;
    if (!rawRes.ok) return;

    if (kind === 'docx') {
        const buf = await rawRes.arrayBuffer();
        if (signal.aborted || item.path !== currentSelectedPath) return;
        const container = document.getElementById('docx-rendered-content');
        try {
            const result = await mammoth.convertToHtml({ arrayBuffer: buf });
            container.innerHTML = sanitizeOrFail(result.value || '<p>(Pusty dokument)</p>', {
                ALLOWED_URI_REGEXP: /^(?:https?|mailto):/i
            });
        } catch {
            container.innerHTML = '<div class="text-danger fw-bold">Błąd podglądu</div>';
        }
        document.getElementById('preview-docx-container').classList.remove('d-none');
        return;
    }

    if (kind === 'excel') {
        const buf = await rawRes.arrayBuffer();
        if (signal.aborted || item.path !== currentSelectedPath) return;
        currentWorkbook = XLSX.read(buf, { type: 'array' });
        renderExcelSheet(currentWorkbook.SheetNames[0]);
        document.getElementById('preview-excel-container').classList.remove('d-none');
        return;
    }

    const blob = await rawRes.blob();
    if (signal.aborted || item.path !== currentSelectedPath) return;
    activeMediaObjectUrl = URL.createObjectURL(blob);

    if (kind === 'pdf') {
        document.getElementById('preview-pdf-frame').src = activeMediaObjectUrl;
        document.getElementById('preview-pdf-container').classList.remove('d-none');
    } else if (kind === 'image') {
        document.getElementById('preview-img').src = activeMediaObjectUrl;
        document.getElementById('preview-image-container').classList.remove('d-none');
    } else if (kind === 'video' || kind === 'audio') {
        const v = document.getElementById('preview-video');
        const a = document.getElementById('preview-audio');
        v.classList.toggle('d-none', kind !== 'video');
        a.classList.toggle('d-none', kind !== 'audio');
        (kind === 'video' ? v : a).src = activeMediaObjectUrl;
        document.getElementById('preview-media-container').classList.remove('d-none');
    } else {
        document.getElementById('preview-hex-container').classList.remove('d-none');
    }
}

function renderExcelSheet(sheetName) {
    if (!currentWorkbook) return;
    const bar = document.getElementById('excel-sheets-bar');
    bar.innerHTML = '';
    currentWorkbook.SheetNames.forEach(name => {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = `btn ${name === sheetName ? 'btn-primary' : 'btn-outline-secondary'}`;
        btn.textContent = name;
        btn.addEventListener('click', () => renderExcelSheet(name));
        bar.appendChild(btn);
    });

    const container = document.getElementById('excel-table-container');
    try {
        const html = XLSX.utils.sheet_to_html(currentWorkbook.Sheets[sheetName]);
        container.innerHTML = sanitizeOrFail(html, { ALLOWED_URI_REGEXP: /^(?:https?|mailto):/i });
        const tbl = container.querySelector('table');
        if (tbl) tbl.className = 'excel-table';
    } catch {
        container.innerHTML = '<div class="text-danger fw-bold">Błąd podglądu</div>';
    }
}

async function performQuickProductSearch(query) {
    if (oracleSearchAbortController) oracleSearchAbortController.abort();
    oracleSearchAbortController = new AbortController();
    const signal = oracleSearchAbortController.signal;

    const dropdown = document.getElementById('oracle-search-dropdown');
    const resultsEl = document.getElementById('oracle-search-results');
    const countEl = document.getElementById('oracle-search-count');
    const spinner = document.getElementById('oracle-search-spinner');

    if (query.trim().length < 2) {
        dropdown.classList.add('d-none');
        return;
    }

    spinner.classList.remove('d-none');
    try {
        const res = await apiFetch(`/api/fs/products/search?q=${encodeURIComponent(query.trim())}&limit=25`, { signal });
        if (signal.aborted || !res.ok) return;
        const products = await res.json();
        if (signal.aborted) return;

        countEl.textContent = `${products.length} wyników`;
        resultsEl.innerHTML = '';

        if (products.length === 0) {
            resultsEl.innerHTML = '<div class="list-group-item bg-dark text-secondary">Brak wyników</div>';
        } else {
            products.forEach(p => {
                const btn = document.createElement('button');
                btn.type = 'button';
                btn.className = 'list-group-item list-group-item-action bg-dark text-light border-secondary py-1 px-2 text-start';
                btn.innerHTML = `<div class="fw-semibold text-warning text-truncate">${escapeHtml(p.name)}</div><div class="text-secondary small">${escapeHtml(p.producer)}</div>`;
                btn.addEventListener('click', () => {
                    dropdown.classList.add('d-none');
                    loadDirectory(p.relativePath);
                });
                resultsEl.appendChild(btn);
            });
        }
        dropdown.classList.remove('d-none');
    } catch (err) {
        if (err.name !== 'AbortError') dropdown.classList.add('d-none');
    } finally {
        spinner.classList.add('d-none');
    }
}

async function refreshCatalogStatus() {
    try {
        const res = await apiFetch('/api/fs/catalog/status');
        if (!res.ok) return;
        const st = await res.json();
        const badge = document.getElementById('catalog-status-badge');
        if (badge) {
            const dt = st.lastRefreshedUtc ? new Date(st.lastRefreshedUtc).toLocaleTimeString('pl-PL') : '-';
            badge.textContent = `Cache: ${st.totalRecords} rek. (${dt})`;
        }
    } catch { }
}

async function triggerCatalogRefresh() {
    const btn = document.getElementById('btn-refresh-catalog');
    if (btn) btn.disabled = true;
    try {
        const res = await apiFetch('/api/fs/catalog/refresh', { method: 'POST' });
        if (res.ok) {
            showToast('Katalog SQL został odświeżony.', 'info');
            await refreshCatalogStatus();
            await loadDirectory(currentDirectoryData?.currentPath || '\\');
        } else {
            showToast('Nie udało się odświeżyć katalogu.', 'error');
        }
    } finally {
        if (btn) btn.disabled = false;
    }
}

document.addEventListener('DOMContentLoaded', () => {
    document.getElementById('btn-up')?.addEventListener('click', navigateUp);
    document.getElementById('btn-home')?.addEventListener('click', () => loadDirectory('\\'));
    document.getElementById('btn-refresh-catalog')?.addEventListener('click', triggerCatalogRefresh);
    document.getElementById('col-sort-name')?.addEventListener('click', () => {
        sortAsc = !sortAsc;
        renderFileList();
    });

    const oracleInput = document.getElementById('oracle-search-input');
    const debouncedQuick = debounce(v => performQuickProductSearch(v), 250);
    oracleInput?.addEventListener('input', e => debouncedQuick(e.target.value));

    document.addEventListener('keydown', e => {
        const activeEl = document.activeElement;
        const isTyping = activeEl && (activeEl.tagName === 'TEXTAREA' || (activeEl.tagName === 'INPUT' && !activeEl.readOnly));

        if (e.key === '/' && !isTyping) {
            e.preventDefault();
            oracleInput?.focus();
            return;
        }
        if (e.key === 'Escape') {
            document.getElementById('oracle-search-dropdown')?.classList.add('d-none');
            if (isTyping) activeEl.blur();
            return;
        }
        if (isTyping) return;

        if (e.key === 'Backspace' || e.key === 'ArrowLeft') {
            e.preventDefault();
            navigateUp();
        } else if (e.key === 'ArrowDown') {
            e.preventDefault();
            if (selectedIndex < currentItems.length - 1) selectRow(selectedIndex + 1);
        } else if (e.key === 'ArrowUp') {
            e.preventDefault();
            if (selectedIndex > 0) selectRow(selectedIndex - 1);
            else if (selectedIndex === -1 && currentItems.length > 0) selectRow(0);
        } else if ((e.key === 'Enter' || e.key === 'ArrowRight') && selectedIndex >= 0) {
            const item = currentItems[selectedIndex];
            if (item?.isDirectory) {
                e.preventDefault();
                handleDoubleClick(item);
            }
        }
    });

    refreshCatalogStatus();
    loadDirectory('\\');
});
