/**
 * PIM (Product Information Management) - Frontend Application Script
 * Architecture: Two-Tier DMZ Gateway / HTTP-Only Cookie Session / Vanilla JS
 * Security: Content-Security-Policy compliant (Zero inline scripts, Fail-Closed DOMPurify, CSRF tokens)
 */

// State
let currentDirectoryData = null;
let selectedIndex = -1;
let filteredItems = [];
let currentSelectedPath = null;
let targetSelectPath = null;
let currentWorkbook = null;
let rootPath = '';

// QA-FE-6 (S-22): AbortController dla podglądu plików i wyszukiwania Oracle ERP
let previewAbortController = null;
let oracleSearchAbortController = null;

// Sorting State
let currentSortField = 'name_clean'; // 'name_clean', 'code', 'type', 'size', 'date'
let currentSortAsc = true;

// DOM Elements cache
let fileListContainer = null;
let fileListBody = null;
let addressInput = null;
let btnUp = null;
let btnHome = null; // FE-UI-HOME-BTN-1
let userRoleBadge = null; // FE-ROLE-1: Statyczny wskaźnik roli użytkownika
let roleLabel = null;
let listStatus = null;
let currentDirDisplay = null;
let previewFilename = null;
let btnDownloadFile = null;
let metaContainer = null;
let oracleDescContainer = null;

// Dual Search DOM Elements (FE-UI-DUAL-SEARCH-1)
// OKNO 1: Wyszukiwarka Oracle ERP
let oracleSearchInput = null;
let oracleSearchDropdown = null;
let oracleSearchResults = null;
let oracleSearchCount = null;
let oracleSearchSpinner = null;
let btnOracleSearchIcon = null;

// OKNO 2: Klasyczne Wyszukiwanie w Plikach SMB
let fileSearchInput = null;
let fileSearchSpinner = null;
let btnFileSearchIcon = null;
let chkSubfolders = null;

// Kompatybilność wsteczna z poprzednimi selektorami (FE-SEARCH-OPT-1)
let filterInput = null;
let fastSearchDropdown = null;
let fastSearchResults = null;
let fastSearchCount = null;
let searchSpinner = null;
let debouncedSearch = null;

// Column Sort Elements
let colSortName = null;
let colSortCode = null;
let colSortSize = null;
let colSortDate = null;

// Preview Elements
let previewEmpty = null;
let previewTextContainer = null;
let previewCodeBlock = null;
let previewDocxContainer = null;
let docxRenderedContent = null;
let previewExcelContainer = null;
let excelSheetsBar = null;
let excelTableContainer = null;
let previewImageContainer = null;
let previewImg = null;
let previewMediaContainer = null;
let previewVideo = null;
let previewAudio = null;
let previewPdfContainer = null;
let previewPdfFrame = null;
let previewHexContainer = null;
let previewHexContent = null;

// Authentication & Session State (FE-4: No sensitive tokens in JavaScript / sessionStorage)
let currentUser = null; // { username: string, role: string, nopr: number | null }
let activeMediaObjectUrl = null;
let maxFileSizeMB = 10;
let currentUploadFullPath = '';

/**
 * FE-1: HTML Sanitization helper with Fail-Closed policy
 * Throws an Error if DOMPurify is not loaded or unsupported.
 * Never falls back to raw HTML.
 */
function sanitizeOrFail(html, opts = {}) {
    if (typeof DOMPurify === 'undefined' || !DOMPurify.isSupported) {
        throw new Error('Biblioteka sanityzacji HTML (DOMPurify) jest niedostępna.');
    }
    return DOMPurify.sanitize(html, opts);
}

/**
 * FE-4 & FE-5: Authenticated Fetch Wrapper
 * - Relies on HTTP-Only cookie (__Host-pim) automatically passed by browser.
 * - Injects CSRF Header (X-Requested-With: pim) on all state-mutating requests (POST, PUT, PATCH, DELETE).
 * - Redirects to login on 401 Unauthorized.
 */
async function authenticatedFetch(url, options = {}) {
    const fetchOptions = { ...options };
    fetchOptions.credentials = 'same-origin';

    const method = (fetchOptions.method || 'GET').toUpperCase();

    // FE-5: Ochrona CSRF dla wszystkich zapytań mutujących stan
    if (['POST', 'PUT', 'PATCH', 'DELETE'].includes(method)) {
        if (!fetchOptions.headers) {
            fetchOptions.headers = {};
        }

        if (fetchOptions.headers instanceof Headers) {
            fetchOptions.headers.set('X-Requested-With', 'pim');
        } else if (Array.isArray(fetchOptions.headers)) {
            fetchOptions.headers.push(['X-Requested-With', 'pim']);
        } else {
            fetchOptions.headers['X-Requested-With'] = 'pim';
        }
    }

    const res = await fetch(url, fetchOptions);

    if (res.status === 401) {
        await handleLogout(false);
        throw new Error("Sesja wygasła. Zaloguj się ponownie.");
    }

    return res;
}

/**
 * FE-SEARCH-OPT-1: Utility debounce function
 * Delays invoking func until after waitMs milliseconds have elapsed since the last call.
 */
function debounce(func, waitMs) {
    let timeout;
    return function executedFunction(...args) {
        const later = () => {
            clearTimeout(timeout);
            func(...args);
        };
        clearTimeout(timeout);
        timeout = setTimeout(later, waitMs);
    };
}

function updateTopBarButtons() {
    const btnUpload = document.getElementById('btn-upload');
    const isUserAdmin = currentUser && currentUser.role === 'admin';
    const currentPath = currentDirectoryData ? currentDirectoryData.currentPath : '';
    const depth = getItemDepth(currentPath);

    if (btnUpload) {
        if (isUserAdmin && depth >= 1) {
            btnUpload.classList.remove('hidden');
        } else {
            btnUpload.classList.add('hidden');
        }
    }
}

/**
 * FE-ROLE-1: Apply user role presentation (Static role badge, no role switching)
 * Single source of truth is currentUser.role returned by the server /login endpoint.
 */
function applyUserRole(role) {
    const badge = userRoleBadge || document.getElementById('user-role-badge');
    const label = roleLabel || document.getElementById('role-label');
    const isUserAdmin = currentUser && currentUser.role === 'admin';

    if (badge && label) {
        if (isUserAdmin) {
            badge.className = "px-2.5 py-1.5 bg-amber-950/70 text-amber-300 rounded border border-amber-700/60 text-xs font-semibold flex items-center gap-1.5 select-none whitespace-nowrap";
            label.innerHTML = '<i class="fa-solid fa-user-shield text-amber-400"></i> Rola: Administrator';
        } else {
            badge.className = "px-2.5 py-1.5 bg-slate-800 text-slate-300 rounded border border-slate-700 text-xs font-semibold flex items-center gap-1.5 select-none whitespace-nowrap";
            label.innerHTML = '<i class="fa-solid fa-user text-blue-400"></i> Rola: Użytkownik';
        }
    }
    updateTopBarButtons();
}

/**
 * FE-PROD-FALLBACK-1: Toast Notification System
 * Displays clean, unobtrusive notifications for fallback routing and status messages.
 */
function showToastNotification(message, type = 'info') {
    let container = document.getElementById('toast-container');
    if (!container) {
        container = document.createElement('div');
        container.id = 'toast-container';
        container.className = 'fixed bottom-10 right-4 z-50 flex flex-col gap-2 pointer-events-none max-w-md';
        document.body.appendChild(container);
    }

    const toast = document.createElement('div');
    const bgClass = type === 'warning' 
        ? 'bg-amber-950/95 border-amber-600/80 text-amber-200' 
        : type === 'error'
        ? 'bg-red-950/95 border-red-600/80 text-red-200'
        : 'bg-blue-950/95 border-blue-600/80 text-blue-200';
    const iconClass = type === 'warning' 
        ? 'fa-triangle-exclamation text-amber-400' 
        : type === 'error'
        ? 'fa-circle-xmark text-red-400'
        : 'fa-circle-info text-blue-400';

    toast.className = `pointer-events-auto px-4 py-2.5 rounded-lg border shadow-xl flex items-center gap-2.5 text-xs font-sans transition-all duration-300 transform translate-y-2 opacity-0 ${bgClass}`;

    const icon = document.createElement('i');
    icon.className = `fa-solid ${iconClass} shrink-0 text-sm`;
    
    const textSpan = document.createElement('span');
    textSpan.className = 'flex-1 leading-snug font-medium';
    textSpan.textContent = message;

    const closeBtn = document.createElement('button');
    closeBtn.className = 'text-slate-400 hover:text-white transition ml-1 shrink-0';
    closeBtn.innerHTML = '<i class="fa-solid fa-xmark text-xs"></i>';
    closeBtn.addEventListener('click', () => {
        toast.classList.add('opacity-0', 'translate-y-2');
        setTimeout(() => toast.remove(), 300);
    });

    toast.appendChild(icon);
    toast.appendChild(textSpan);
    toast.appendChild(closeBtn);
    container.appendChild(toast);

    requestAnimationFrame(() => {
        toast.classList.remove('opacity-0', 'translate-y-2');
    });

    setTimeout(() => {
        if (toast.parentElement) {
            toast.classList.add('opacity-0', 'translate-y-2');
            setTimeout(() => toast.remove(), 300);
        }
    }, 5000);
}

function showToast(message, type = 'info') {
    showToastNotification(message, type);
}

/**
 * FE-UI-DUAL-SEARCH-1 & FE-PROD-FALLBACK-1: Szybkie wyszukiwanie towarów przez Oracle ERP
 */
async function performOracleSearch(query) {
    // QA-FE-6 (S-22): Anulowanie poprzedniego nierozstrzygniętego zapytania do bazy Oracle ERP
    if (oracleSearchAbortController) {
        oracleSearchAbortController.abort();
    }
    oracleSearchAbortController = new AbortController();
    const currentSignal = oracleSearchAbortController.signal;
    const dropdown = oracleSearchDropdown || document.getElementById('oracle-search-dropdown') || fastSearchDropdown;
    const resultsContainer = oracleSearchResults || document.getElementById('oracle-search-results') || fastSearchResults;
    const countLabel = oracleSearchCount || document.getElementById('oracle-search-count') || fastSearchCount;
    const spinner = oracleSearchSpinner || document.getElementById('oracle-search-spinner') || searchSpinner;

    if (!dropdown || !resultsContainer) return;

    const trimmed = (query || '').trim();
    if (trimmed.length < 2) {
        dropdown.classList.add('hidden');
        if (spinner) spinner.classList.add('hidden');
        return;
    }

    try {
        if (spinner) spinner.classList.remove('hidden');
        const res = await authenticatedFetch(`/api/fs/products/search?q=${encodeURIComponent(trimmed)}&limit=25`, { signal: currentSignal });
        if (currentSignal.aborted) return;
        if (!res.ok) {
            dropdown.classList.add('hidden');
            return;
        }

        const products = await res.json();
        if (currentSignal.aborted) return;
        if (!Array.isArray(products) || products.length === 0) {
            resultsContainer.innerHTML = `<div class="p-3 text-center text-xs text-slate-400 font-sans">Brak pasujących towarów w bazie Oracle dla "${escapeHtml(trimmed)}"</div>`;
            if (countLabel) countLabel.textContent = '0 wyników (max 25 z ERP)';
            dropdown.classList.remove('hidden');
            return;
        }

        if (countLabel) countLabel.textContent = `${products.length} znalezionych (max 25 z ERP)`;
        resultsContainer.innerHTML = '';

        products.forEach((prod) => {
            const itemDiv = document.createElement('div');
            itemDiv.className = 'p-2.5 hover:bg-amber-600/20 cursor-pointer transition flex items-center justify-between gap-2 border-b border-slate-800/40 select-none';
            itemDiv.setAttribute('role', 'button');
            itemDiv.setAttribute('tabindex', '0');

            const ntwrBadge = prod.ntwr 
                ? `<span class="bg-amber-950/80 text-amber-300 border border-amber-700/60 px-1.5 py-0.5 rounded text-[11px] font-bold font-mono shrink-0">${escapeHtml(prod.ntwr)}</span>`
                : '';
            const indexBadge = prod.indexCode
                ? `<span class="text-slate-400 font-mono text-[10px] bg-slate-800 px-1 py-0.5 rounded border border-slate-700 shrink-0">${escapeHtml(prod.indexCode)}</span>`
                : '';
            const producerBadge = prod.producer
                ? `<span class="text-blue-300 font-sans text-[10px] bg-blue-950/60 border border-blue-800/50 px-1.5 py-0.5 rounded shrink-0 flex items-center gap-1"><i class="fa-solid fa-industry text-[9px]"></i> ${escapeHtml(prod.producer)}</span>`
                : '';
            const statusBadge = prod.folderExists
                ? `<span class="text-emerald-400 text-[10px] font-sans flex items-center gap-1 shrink-0"><i class="fa-solid fa-folder-check"></i> Na dysku</span>`
                : `<span class="text-slate-500 text-[10px] font-sans shrink-0">Brak folderu</span>`;

            itemDiv.innerHTML = `
                <div class="flex items-center gap-2 min-w-0 flex-1">
                    ${ntwrBadge}
                    <div class="min-w-0 flex-1">
                        <div class="text-slate-200 font-sans text-xs font-semibold truncate" title="${escapeHtml(prod.name)}">${escapeHtml(prod.name)}</div>
                        <div class="flex items-center gap-2 mt-0.5">
                            ${producerBadge}
                            ${indexBadge}
                        </div>
                    </div>
                </div>
                ${statusBadge}
            `;

            // FE-PROD-FALLBACK-1: Inteligentny fallback po wyborze towaru bez folderu
            const handleSelect = () => {
                dropdown.classList.add('hidden');
                if (oracleSearchInput) oracleSearchInput.value = '';
                if (filterInput && filterInput !== fileSearchInput) filterInput.value = '';

                if (prod.folderExists && prod.relativePath) {
                    loadDirectory(prod.relativePath);
                } else if (prod.producerPath || prod.producer) {
                    const targetProducer = prod.producerPath || ('\\' + prod.producer.trim().replace(/^[\\/]+/, ''));
                    loadDirectory(targetProducer);
                    showToastNotification(`Towar [${prod.ntwr}] "${prod.name}" nie posiada jeszcze własnego katalogu. Otwarto katalog producenta: ${prod.producer}`, 'info');
                } else {
                    loadDirectory('\\');
                    showToastNotification(`Katalog towaru [${prod.ntwr}] nie istnieje w zasobach plikowych.`, 'warning');
                }
                if (fileListContainer) fileListContainer.focus();
            };

            itemDiv.addEventListener('click', handleSelect);
            itemDiv.addEventListener('keydown', (e) => {
                if (e.key === 'Enter' || e.key === ' ') {
                    e.preventDefault();
                    handleSelect();
                } else if (e.key === 'ArrowDown') {
                    e.preventDefault();
                    const next = itemDiv.nextElementSibling;
                    if (next && next.getAttribute('role') === 'button') {
                        next.focus();
                    }
                } else if (e.key === 'ArrowUp') {
                    e.preventDefault();
                    const prev = itemDiv.previousElementSibling;
                    if (prev && prev.getAttribute('role') === 'button') {
                        prev.focus();
                    } else if (oracleSearchInput) {
                        oracleSearchInput.focus();
                    } else if (filterInput) {
                        filterInput.focus();
                    }
                } else if (e.key === 'Escape') {
                    e.preventDefault();
                    dropdown.classList.add('hidden');
                    if (oracleSearchInput) {
                        oracleSearchInput.focus();
                    } else if (filterInput) {
                        filterInput.focus();
                    }
                }
            });

            resultsContainer.appendChild(itemDiv);
        });

        dropdown.classList.remove('hidden');
    } catch (err) {
        if (err.name === 'AbortError' || currentSignal.aborted) {
            return;
        }
        console.error("Błąd wyszukiwania towarów w Oracle ERP:", err);
        dropdown.classList.add('hidden');
    } finally {
        if (!currentSignal.aborted && spinner) {
            spinner.classList.add('hidden');
        }
    }
}

/**
 * FE-SEARCH-OPT-1: Alias dla zgodności z poprzednią implementacją
 */
async function performFastProductSearch(query) {
    return performOracleSearch(query);
}

function updateUserBadge() {
    const nameEl = document.getElementById('user-display-name');
    const noprEl = document.getElementById('user-nopr-display');

    if (currentUser && currentUser.username) {
        if (nameEl) nameEl.textContent = currentUser.username;
        if (noprEl) noprEl.textContent = currentUser.nopr ? `NOPR: ${currentUser.nopr}` : '';
    } else {
        if (nameEl) nameEl.textContent = 'Niezalogowany';
        if (noprEl) noprEl.textContent = '';
    }
}

function checkSession() {
    const savedUser = sessionStorage.getItem('pim_user');
    if (savedUser) {
        try {
            currentUser = JSON.parse(savedUser);
            if (currentUser && currentUser.username) {
                applyUserRole(currentUser.role);
                updateUserBadge();
                document.getElementById('login-overlay').classList.add('hidden');
                return;
            }
        } catch {
            // Invalid JSON in sessionStorage
        }
    }
    showLoginOverlay();
}

function showLoginOverlay() {
    currentUser = null;
    applyUserRole('user');
    updateUserBadge();
    const overlay = document.getElementById('login-overlay');
    if (overlay) overlay.classList.remove('hidden');
    const usernameInput = document.getElementById('login-username-input');
    if (usernameInput) usernameInput.focus();
}

/**
 * FE-4 & FE-5: Login handler
 * Passes CSRF header, stores ONLY presentation data in sessionStorage (NO JWT token in JS).
 */
async function handleLogin() {
    const usernameInput = document.getElementById('login-username-input');
    const passwordInput = document.getElementById('login-password-input');
    const errorMsg = document.getElementById('login-error-msg');
    const errorText = document.getElementById('login-error-text');
    const btnDoLogin = document.getElementById('btn-do-login');

    const login = usernameInput.value.trim();
    const password = passwordInput.value;

    if (!login || !password) {
        errorText.textContent = "Wprowadź login i hasło.";
        errorMsg.classList.remove('hidden');
        return;
    }

    try {
        btnDoLogin.disabled = true;
        btnDoLogin.innerHTML = '<i class="fa-solid fa-spinner fa-spin"></i> Logowanie...';
        errorMsg.classList.add('hidden');

        // Gateway weryfikuje nagłówek X-Requested-With i ustawi ciasteczko __Host-pim
        const res = await fetch('/api/fs/login', {
            method: 'POST',
            credentials: 'same-origin',
            headers: {
                'Content-Type': 'application/json',
                'X-Requested-With': 'pim'
            },
            body: JSON.stringify({ login, password })
        });

        const data = await res.json();

        if (res.ok && data.success) {
            // FE-4: W sessionStorage zapisujemy wyłącznie profil użytkownika BEZ tokenu JWT
            currentUser = {
                username: data.username,
                role: data.role,
                nopr: data.nopr
            };
            sessionStorage.setItem('pim_user', JSON.stringify(currentUser));

            applyUserRole(data.role);
            updateUserBadge();
            document.getElementById('login-overlay').classList.add('hidden');
            passwordInput.value = '';

            await loadDirectory(addressInput.value || '');
            if (fileListContainer) fileListContainer.focus();
        } else {
            errorText.textContent = data.message || "Nieprawidłowy login lub hasło.";
            errorMsg.classList.remove('hidden');
        }
    } catch (err) {
        console.error("Błąd podczas logowania:", err);
        errorText.textContent = "Błąd połączenia z serwerem logowania.";
        errorMsg.classList.remove('hidden');
    } finally {
        btnDoLogin.disabled = false;
        btnDoLogin.innerHTML = '<i class="fa-solid fa-right-to-bracket"></i> Zaloguj się';
    }
}

/**
 * FE-4: Logout handler
 * Invalidates backend session and clears __Host-pim cookie and sessionStorage.
 */
async function handleLogout(callServer = true) {
    if (callServer) {
        try {
            await authenticatedFetch('/api/fs/logout', {
                method: 'POST'
            });
        } catch {
            // Ignore network or 401 errors on logout
        }
    }

    sessionStorage.removeItem('pim_user');
    currentUser = null;

    if (activeMediaObjectUrl) {
        URL.revokeObjectURL(activeMediaObjectUrl);
        activeMediaObjectUrl = null;
    }

    showLoginOverlay();
}

// Upload Modal Functions
async function openUploadModal() {
    const uploadModal = document.getElementById('upload-modal');
    const targetDirInput = document.getElementById('upload-target-dir');
    const errorMsg = document.getElementById('upload-error-msg');
    const successMsg = document.getElementById('upload-success-msg');
    const fileInput = document.getElementById('upload-file-input');
    const typeContainer = document.getElementById('upload-type-container');

    if (!uploadModal) return;

    if (errorMsg) errorMsg.classList.add('hidden');
    if (successMsg) successMsg.classList.add('hidden');
    if (fileInput) fileInput.value = '';

    currentUploadFullPath = currentDirectoryData ? currentDirectoryData.currentPath : '';
    if (targetDirInput) {
        targetDirInput.value = getRelativePathFromRoot(currentUploadFullPath);
    }

    const depth = getItemDepth(currentUploadFullPath);

    if (depth >= 2) {
        if (typeContainer) typeContainer.classList.remove('hidden');
    } else {
        if (typeContainer) typeContainer.classList.add('hidden');
    }

    uploadModal.classList.remove('hidden');

    if (depth >= 2) {
        await loadUploadTypes();
    }
}

function closeUploadModal() {
    const uploadModal = document.getElementById('upload-modal');
    if (uploadModal) uploadModal.classList.add('hidden');
}

async function loadUploadTypes() {
    const select = document.getElementById('upload-file-type-select');
    if (!select) return;
    select.innerHTML = '<option value="">Ładowanie słownika SLZ...</option>';

    try {
        const res = await authenticatedFetch('/api/fs/upload-types');
        if (res.ok) {
            const types = await res.json();
            select.innerHTML = '';
            types.forEach(t => {
                const opt = document.createElement('option');
                opt.value = t;
                opt.textContent = t;
                select.appendChild(opt);
            });
        } else {
            select.innerHTML = '<option value="SPECYFIKACJA SK">SPECYFIKACJA SK</option>';
        }
    } catch (err) {
        console.error("Błąd pobierania słownika SLZ:", err);
        select.innerHTML = '<option value="SPECYFIKACJA SK">SPECYFIKACJA SK</option>';
    }
}

async function handleUploadSubmit() {
    const fileInput = document.getElementById('upload-file-input');
    const typeSelect = document.getElementById('upload-file-type-select');
    const btnDoUpload = document.getElementById('btn-do-upload');
    const errorMsg = document.getElementById('upload-error-msg');
    const errorText = document.getElementById('upload-error-text');
    const successMsg = document.getElementById('upload-success-msg');
    const successText = document.getElementById('upload-success-text');

    if (!fileInput.files || fileInput.files.length === 0) {
        errorText.textContent = "Proszę wybrać plik z dysku.";
        errorMsg.classList.remove('hidden');
        return;
    }

    const file = fileInput.files[0];

    // Strict Whitelist (zbieżna z serwerem i BE-5)
    const allowedExts = ['.pdf', '.docx', '.doc', '.xlsx', '.xls', '.csv', '.jpg', '.jpeg', '.png', '.webp', '.tif', '.tiff', '.txt', '.json'];
    const fileExt = '.' + (file.name.split('.').pop() || '').toLowerCase();
    if (!allowedExts.includes(fileExt)) {
        errorText.textContent = `Niedozwolony format pliku '${fileExt}'. Dozwolone formaty: PDF, DOCX, DOC, XLSX, XLS, CSV, JPG, PNG, WEBP, TIF, TXT, JSON.`;
        errorMsg.classList.remove('hidden');
        return;
    }

    // Check file size
    const maxSizeBytes = maxFileSizeMB * 1024 * 1024;
    if (file.size > maxSizeBytes) {
        const mb = (file.size / (1024 * 1024)).toFixed(1);
        errorText.textContent = `Plik jest zbyt duży (${mb} MB). Maksymalny dopuszczalny rozmiar to ${maxFileSizeMB} MB.`;
        errorMsg.classList.remove('hidden');
        return;
    }

    const currentPath = currentUploadFullPath || (currentDirectoryData ? currentDirectoryData.currentPath : '');
    const depth = getItemDepth(currentPath);

    const formData = new FormData();
    formData.append('file', file);
    formData.append('targetPath', currentPath);
    formData.append('fileType', depth >= 2 ? typeSelect.value : '');
    formData.append('folderDepth', depth);

    try {
        btnDoUpload.disabled = true;
        btnDoUpload.innerHTML = '<i class="fa-solid fa-spinner fa-spin"></i> Wgrywanie...';
        errorMsg.classList.add('hidden');
        successMsg.classList.add('hidden');

        // FE-5: authenticatedFetch automatycznie doda nagłówek X-Requested-With: pim
        const res = await authenticatedFetch('/api/fs/upload', {
            method: 'POST',
            body: formData
        });

        const data = await res.json();

        if (res.ok && data.success) {
            successText.textContent = data.message || "Plik został pomyślnie dodany.";
            successMsg.classList.remove('hidden');

            setTimeout(() => {
                closeUploadModal();
                loadDirectory(addressInput.value || '');
            }, 1200);
        } else {
            errorText.textContent = data.message || "Błąd podczas wgrywania pliku.";
            errorMsg.classList.remove('hidden');
        }
    } catch (err) {
        console.error("Błąd podczas wysyłania pliku:", err);
        errorText.textContent = err.message || "Błąd połączenia z serwerem podczas wgrywania pliku.";
        errorMsg.classList.remove('hidden');
    } finally {
        btnDoUpload.disabled = false;
        btnDoUpload.innerHTML = '<i class="fa-solid fa-upload"></i> Wgraj plik';
    }
}

// Manual Archive Function
async function handleArchiveFile() {
    if (selectedIndex < 0 || selectedIndex >= filteredItems.length) return;
    const item = filteredItems[selectedIndex];
    if (!item || item.isDirectory) return;

    if (!currentUser || currentUser.role !== 'admin') {
        alert("Brak uprawnień. Tylko Administrator może archiwizować pliki.");
        return;
    }

    const confirmed = confirm(`Czy na pewno chcesz przenieść plik '${item.name}' do Archiwum?`);
    if (!confirmed) return;

    try {
        const res = await authenticatedFetch('/api/fs/archive', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({
                filePath: item.path
            })
        });

        const data = await res.json();
        if (res.ok && data.success) {
            await loadDirectory(addressInput.value || '');
        } else {
            alert(data.message || "Błąd podczas archiwizowania pliku.");
        }
    } catch (err) {
        console.error("Błąd archiwizacji:", err);
        alert(err.message || "Błąd połączenia z serwerem podczas archiwizowania.");
    }
}

// Load Version Info from backend
async function loadVersionInfo() {
    try {
        const res = await authenticatedFetch('/api/fs/version');
        if (res.ok) {
            const data = await res.json();
            rootPath = data.rootPath || '';
            if (data.maxFileSizeMB) {
                maxFileSizeMB = data.maxFileSizeMB;
            }
        }
    } catch (err) {
        console.error("Błąd odczytu wersji:", err);
    }
}

/**
 * FE-3: Event registration using pure addEventListener (Zero inline attributes)
 */
function setupSortHeaderListeners() {
    if (colSortName) {
        colSortName.addEventListener('click', () => {
            if (currentSortField === 'name_clean') {
                currentSortAsc = !currentSortAsc;
            } else {
                currentSortField = 'name_clean';
                currentSortAsc = true;
            }
            updateSortHeaderIcons();
            applyFilter();
        });
    }

    if (colSortCode) {
        colSortCode.addEventListener('click', () => {
            if (currentSortField === 'code') {
                currentSortField = 'type';
                currentSortAsc = true;
            } else if (currentSortField === 'type') {
                currentSortField = 'code';
                currentSortAsc = !currentSortAsc;
            } else {
                currentSortField = 'code';
                currentSortAsc = true;
            }
            updateSortHeaderIcons();
            applyFilter();
        });
    }

    if (colSortSize) {
        colSortSize.addEventListener('click', () => {
            if (currentSortField === 'size') {
                currentSortAsc = !currentSortAsc;
            } else {
                currentSortField = 'size';
                currentSortAsc = false;
            }
            updateSortHeaderIcons();
            applyFilter();
        });
    }

    if (colSortDate) {
        colSortDate.addEventListener('click', () => {
            if (currentSortField === 'date') {
                currentSortAsc = !currentSortAsc;
            } else {
                currentSortField = 'date';
                currentSortAsc = false;
            }
            updateSortHeaderIcons();
            applyFilter();
        });
    }
}

function updateSortHeaderIcons() {
    const iconName = document.getElementById('icon-sort-name');
    const iconCode = document.getElementById('icon-sort-code');
    const iconSize = document.getElementById('icon-sort-size');
    const iconDate = document.getElementById('icon-sort-date');

    [iconName, iconCode, iconSize, iconDate].forEach(icon => {
        if (icon) {
            icon.classList.add('hidden');
            icon.className = 'fa-solid text-[10px] hidden text-blue-400';
        }
    });

    if (currentSortField === 'name_clean' && iconName) {
        iconName.classList.remove('hidden');
        iconName.className = `fa-solid ${currentSortAsc ? 'fa-arrow-down-a-z' : 'fa-arrow-up-z-a'} text-blue-400 text-[10px]`;
    } else if (currentSortField === 'code' && iconCode) {
        iconCode.classList.remove('hidden');
        iconCode.className = `fa-solid ${currentSortAsc ? 'fa-arrow-down-1-9' : 'fa-arrow-up-9-1'} text-blue-400 text-[10px]`;
    } else if (currentSortField === 'type' && iconCode) {
        iconCode.classList.remove('hidden');
        iconCode.className = `fa-solid ${currentSortAsc ? 'fa-arrow-down-a-z' : 'fa-arrow-up-z-a'} text-blue-400 text-[10px]`;
    } else if (currentSortField === 'size' && iconSize) {
        iconSize.classList.remove('hidden');
        iconSize.className = `fa-solid ${currentSortAsc ? 'fa-arrow-down-short-wide' : 'fa-arrow-up-wide-short'} text-blue-400 text-[10px]`;
    } else if (currentSortField === 'date' && iconDate) {
        iconDate.classList.remove('hidden');
        iconDate.className = `fa-solid ${currentSortAsc ? 'fa-arrow-down-short-wide' : 'fa-arrow-up-wide-short'} text-blue-400 text-[10px]`;
    }
}

// Helper: Parse item name into { codeStr, codeNum, cleanName }
function parseItemName(name) {
    if (!name) return { codeStr: '', codeNum: null, cleanName: '' };
    const underscoreIdx = name.indexOf('_');
    if (underscoreIdx > 0) {
        const codeStr = name.substring(0, underscoreIdx).trim();
        const cleanName = name.substring(underscoreIdx + 1).trim();
        const codeNum = !isNaN(codeStr) && codeStr !== '' ? parseInt(codeStr, 10) : null;
        return { codeStr, codeNum, cleanName };
    }
    return { codeStr: '', codeNum: null, cleanName: name.trim() };
}

// Custom Sort Function supporting [Kod]_[Nazwa] pattern
function sortItems(items, field, asc) {
    const sorted = [...items];
    const mult = asc ? 1 : -1;

    sorted.sort((a, b) => {
        // Directories always first
        if (a.isDirectory !== b.isDirectory) {
            return a.isDirectory ? -1 : 1;
        }

        const parsedA = parseItemName(a.name);
        const parsedB = parseItemName(b.name);

        if (field === 'name_clean') {
            const cmpName = parsedA.cleanName.localeCompare(parsedB.cleanName, 'pl', { sensitivity: 'base', numeric: true });
            if (cmpName !== 0) return cmpName * mult;

            if (parsedA.codeNum !== null && parsedB.codeNum !== null) {
                return (parsedA.codeNum - parsedB.codeNum) * mult;
            }
            return parsedA.codeStr.localeCompare(parsedB.codeStr, 'pl', { sensitivity: 'base', numeric: true }) * mult;
        }

        if (field === 'code') {
            if (parsedA.codeNum !== null && parsedB.codeNum !== null) {
                const cmpCode = parsedA.codeNum - parsedB.codeNum;
                if (cmpCode !== 0) return cmpCode * mult;
            } else if (parsedA.codeStr !== '' || parsedB.codeStr !== '') {
                const cmpCodeStr = parsedA.codeStr.localeCompare(parsedB.codeStr, 'pl', { sensitivity: 'base', numeric: true });
                if (cmpCodeStr !== 0) return cmpCodeStr * mult;
            }
            return parsedA.cleanName.localeCompare(parsedB.cleanName, 'pl', { sensitivity: 'base', numeric: true }) * mult;
        }

        if (field === 'type') {
            const extA = a.isDirectory ? '' : (a.extension || '');
            const extB = b.isDirectory ? '' : (b.extension || '');
            const cmpExt = extA.localeCompare(extB, 'pl', { sensitivity: 'base' });
            if (cmpExt !== 0) return cmpExt * mult;
            return parsedA.cleanName.localeCompare(parsedB.cleanName, 'pl', { sensitivity: 'base' }) * mult;
        }

        if (field === 'size') {
            const sizeA = a.sizeBytes || 0;
            const sizeB = b.sizeBytes || 0;
            if (sizeA !== sizeB) return (sizeA - sizeB) * mult;
            return parsedA.cleanName.localeCompare(parsedB.cleanName, 'pl', { sensitivity: 'base' }) * mult;
        }

        if (field === 'date') {
            const timeA = a.dateModified ? new Date(a.dateModified).getTime() : 0;
            const timeB = b.dateModified ? new Date(b.dateModified).getTime() : 0;
            if (timeA !== timeB) return (timeA - timeB) * mult;
            return parsedA.cleanName.localeCompare(parsedB.cleanName, 'pl', { sensitivity: 'base' }) * mult;
        }

        return 0;
    });

    return sorted;
}

// Helper: Extract Parent Folder Path from UNC or local path
function getParentFolderPath(fullPath) {
    if (!fullPath || fullPath === '\\' || fullPath === '/') return '\\';
    const normalized = fullPath.replace(/\\/g, '/').replace(/\/+$/, '');
    const lastSlash = normalized.lastIndexOf('/');
    if (lastSlash < 0) return '\\';
    if (lastSlash === 0) return '\\';
    return normalized.substring(0, lastSlash).replace(/\//g, '\\');
}

// Helper: Compute Relative Path from Root
function getRelativePathFromRoot(p) {
    return p || '\\';
}

// Helper: Compute Item Folder Depth (Root = 0, Producent = 1, Produkt = 2)
function getItemDepth(p) {
    return p ? p.split(/[\\/]+/).filter(Boolean).length : 0;
}

// Helper: Check if currently at Root directory
function isAtRootDirectory() {
    const p = currentDirectoryData ? (currentDirectoryData.relativePath || currentDirectoryData.currentPath || '') : (addressInput ? addressInput.value : '');
    const clean = (p || '').replace(/[\\/]+$/, '').trim();
    return clean === '' || clean === '\\' || clean === '/';
}

// FE-NAV-FAILSAFE-1: Aktualizacja stanu przycisków nawigacyjnych (W górę)
function updateNavigationButtons() {
    const atRoot = isAtRootDirectory();
    if (btnUp) {
        btnUp.disabled = atRoot;
        if (atRoot) {
            btnUp.classList.add('opacity-50', 'cursor-not-allowed');
        } else {
            btnUp.classList.remove('opacity-50', 'cursor-not-allowed');
        }
    }
}

// FE-NAV-FAILSAFE-1: Odporna nawigacja w górę z pamięcią lokacji i klienckim fallbackiem
function navigateUp() {
    const atRoot = isAtRootDirectory();
    if (atRoot) return;

    const queryText = (fileSearchInput ? fileSearchInput.value : (filterInput ? filterInput.value : '')).trim();

    if (queryText.length > 0 && selectedIndex >= 0 && selectedIndex < filteredItems.length) {
        const selectedItem = filteredItems[selectedIndex];
        const targetFolder = getParentFolderPath(selectedItem.path);

        targetSelectPath = selectedItem.path;
        if (fileSearchInput) fileSearchInput.value = '';
        if (filterInput) filterInput.value = '';
        loadDirectory(targetFolder);
        return;
    }

    if (fileSearchInput) fileSearchInput.value = '';
    if (filterInput) filterInput.value = '';

    // 1. Sprawdzamy czy backend dostarczył poprawny parentPath
    if (currentDirectoryData && currentDirectoryData.parentPath && currentDirectoryData.parentPath !== currentDirectoryData.currentPath) {
        targetSelectPath = currentDirectoryData.currentPath;
        loadDirectory(currentDirectoryData.parentPath);
        return;
    }

    // 2. Kliencki mechanizm odzyskiwania stanu (Fail-Safe fallback)
    const current = (currentDirectoryData ? (currentDirectoryData.relativePath || currentDirectoryData.currentPath) : (addressInput ? addressInput.value : '')) || '';
    const parts = current.split(/[\\/]+/).filter(Boolean);
    if (parts.length > 1) {
        parts.pop(); // Usunięcie ostatniego segmentu
        loadDirectory('\\' + parts.join('\\'));
    } else {
        loadDirectory('\\'); // Powrót do katalogu głównego
    }
}

// Load Directory / Perform Search
async function loadDirectory(path) {
    try {
        if (listStatus) listStatus.textContent = "Ładowanie danych...";

        const queryText = (fileSearchInput ? fileSearchInput.value : (filterInput ? filterInput.value : '')).trim();
        let endpoint = `/api/fs/ls?path=${encodeURIComponent(path || '')}`;

        if (chkSubfolders && chkSubfolders.checked && queryText.length > 0) {
            endpoint = `/api/fs/search?path=${encodeURIComponent(path || '')}&query=${encodeURIComponent(queryText)}`;
        }

        const res = await authenticatedFetch(endpoint);
        if (!res.ok) {
            const err = await res.json().catch(() => ({}));
            showToastNotification("Nie można otworzyć katalogu: " + (err.message || "Brak dostępu"), 'warning');
            updateNavigationButtons();
            return;
        }

        currentDirectoryData = await res.json();
        const displayRelPath = currentDirectoryData.relativePath || getRelativePathFromRoot(currentDirectoryData.currentPath);
        if (addressInput) addressInput.value = displayRelPath;
        if (currentDirDisplay) currentDirDisplay.textContent = displayRelPath;

        // FE-NAV-FAILSAFE-1: Przycisk W górę aktywny zawsze, o ile nie jesteśmy w katalogu głównym
        updateNavigationButtons();

        applyFilter();

        if (listStatus) {
            if (chkSubfolders && chkSubfolders.checked && queryText.length > 0) {
                if (filteredItems.length >= 500) {
                    listStatus.textContent = `Wyszukiwanie w podfolderach: znaleziono 500 wyników (osiągnięto maksymalny limit serwera 500 rekordów — zawęź frazę)`;
                } else {
                    listStatus.textContent = `Wyszukiwanie w podfolderach: znaleziono ${filteredItems.length} wyników dla "${queryText}"`;
                }
            } else {
                listStatus.textContent = `${currentDirectoryData.totalDirectories} kat, ${currentDirectoryData.totalFiles} plików (${currentDirectoryData.totalSizeFormatted})`;
            }
        }

    } catch (err) {
        console.error("Błąd odczytu katalogu:", err);
        if (listStatus) listStatus.textContent = "Błąd odczytu katalogu";
        updateNavigationButtons();
    }
}

// Filter / Search Items with Role Rules & Custom Sorting
function applyFilter() {
    if (!currentDirectoryData) return;

    updateTopBarButtons();

    const queryText = (fileSearchInput ? fileSearchInput.value : (filterInput ? filterInput.value : '')).toLowerCase().trim();
    const isSearchingSubfolders = chkSubfolders && chkSubfolders.checked && queryText.length > 0;
    let baseList = [...currentDirectoryData.items];

    if (isSearchingSubfolders) {
        baseList = currentDirectoryData.items;
    } else if (queryText.length > 0) {
        baseList = currentDirectoryData.items.filter(item =>
            item.name.toLowerCase().includes(queryText) ||
            item.extension.toLowerCase().includes(queryText)
        );
    }

    // Role filtering (BFLA client-side presentation filter - FE-ROLE-1)
    let roleFiltered = [];
    if (!currentUser || currentUser.role !== 'admin') {
        const currentDirDepth = getItemDepth(currentDirectoryData.currentPath);

        roleFiltered = baseList.filter(item => {
            // Rule 1: Exclude folder named "Archiwum" (case-insensitive)
            if (item.isDirectory && item.name.toLowerCase() === 'archiwum') {
                return false;
            }

            // Rule 2: Exclude loose files in Producent folder (level 1) or Root (level 0)
            if (!item.isDirectory) {
                if (!isSearchingSubfolders) {
                    if (currentDirDepth <= 1) return false;
                } else {
                    const parentPath = getParentFolderPath(item.path);
                    const parentDepth = getItemDepth(parentPath);
                    if (parentDepth <= 1) return false;
                }
            }

            // Rule 3: Exclude items inside any "Archiwum" directory when searching subfolders
            if (isSearchingSubfolders) {
                const relPath = getRelativePathFromRoot(item.path).toLowerCase();
                const parts = relPath.split('\\').map(p => p.trim());
                if (parts.includes('archiwum')) {
                    return false;
                }
            }

            return true;
        });
    } else {
        roleFiltered = baseList;
    }

    // Apply Custom Sorting
    filteredItems = sortItems(roleFiltered, currentSortField, currentSortAsc);

    renderFileList();

    if (filteredItems.length > 0) {
        let focusIdx = 0;
        if (targetSelectPath) {
            const foundIdx = filteredItems.findIndex(i => i.path.toLowerCase() === targetSelectPath.toLowerCase());
            if (foundIdx !== -1) {
                focusIdx = foundIdx;
            }
            targetSelectPath = null;
        }
        setSelectedIndex(focusIdx);
    } else {
        setSelectedIndex(-1);
        clearPreview();
    }
}

// Render Table Rows with Code & Clean Name Badges
function renderFileList() {
    if (!fileListBody) return;
    fileListBody.innerHTML = '';

    filteredItems.forEach((item, index) => {
        const row = document.createElement('div');
        row.className = `file-row grid grid-cols-12 gap-1 px-3 py-1 items-center cursor-pointer transition text-xs border-b border-slate-800/30 ${index === selectedIndex ? 'selected' : 'hover:bg-slate-800/60'}`;
        row.dataset.index = index;

        const icon = item.isDirectory
            ? '<i class="fa-solid fa-folder text-amber-400 mr-2"></i>'
            : getFileIcon(item.extension);

        let badgeHtml = '';
        if (currentUser && currentUser.role === 'admin') {
            if (item.isDirectory && item.name.toLowerCase() === 'archiwum') {
                badgeHtml = '<span class="ml-2 text-[10px] bg-amber-950 text-amber-400 border border-amber-800/60 px-1.5 py-0.5 rounded font-sans font-bold shrink-0">Archiwum</span>';
            } else if (!item.isDirectory) {
                const parentDepth = getItemDepth(getParentFolderPath(item.path));
                if (parentDepth <= 1) {
                    badgeHtml = '<span class="ml-2 text-[10px] bg-blue-950 text-blue-400 border border-blue-800/60 px-1.5 py-0.5 rounded font-sans font-bold shrink-0">Plik producenta</span>';
                }
            }
        }

        const displayRelPath = item.relativePath || getRelativePathFromRoot(item.path);
        const cleanRel = displayRelPath.replace(/^\\+/, '');
        const parts = cleanRel.split('\\').filter(p => p.length > 0);

        let producerBadgeHtml = '';
        if (parts.length > 1) {
            const producerName = parts[0];
            producerBadgeHtml = `<span class="ml-auto text-[10px] bg-blue-950/80 text-blue-300 border border-blue-700/60 px-1.5 py-0.5 rounded font-mono shrink-0 flex items-center gap-1 shadow-sm max-w-[130px] truncate" title="Producent: ${escapeHtml(producerName)}"><i class="fa-solid fa-industry text-blue-400 text-[9px] shrink-0"></i> <span class="truncate">${escapeHtml(producerName)}</span></span>`;
        }

        const parsed = parseItemName(item.name);

        // FE-SEARCH-GRID-1: Defensive CSS Grid & Flexbox - min-w-0, overflow-hidden and truncate isolation
        row.innerHTML = `
            <div class="col-span-6 min-w-0 flex items-center gap-1.5 pr-2 overflow-hidden" title="${escapeHtml(displayRelPath)}">
                <span class="shrink-0 flex items-center">${icon}</span>
                <div class="min-w-0 flex-1 flex items-center gap-1 overflow-hidden">
                    ${parsed.codeStr ? `<span class="bg-slate-800 text-amber-300 font-bold border border-slate-700 px-1.5 py-0.5 rounded text-[11px] font-mono shrink-0 shadow-sm" title="Kod: ${escapeHtml(parsed.codeStr)}">${escapeHtml(parsed.codeStr)}</span>` : ''}
                    <span class="truncate ${item.isDirectory ? 'font-semibold text-slate-100' : 'text-slate-300'}">${escapeHtml(parsed.cleanName)}</span>
                </div>
                ${producerBadgeHtml}
                ${badgeHtml}
            </div>
            <div class="col-span-2 min-w-0 text-right text-slate-400 uppercase text-[11px] truncate">${item.isDirectory ? 'KATALOG' : escapeHtml(item.extension)}</div>
            <div class="col-span-2 min-w-0 text-right text-slate-400 text-[11px] font-mono truncate">${item.formattedSize}</div>
            <div class="col-span-2 min-w-0 text-right text-slate-400 text-[10px] font-mono truncate">${formatDate(item.dateModified)}</div>
        `;

        // FE-3: Czyste addEventListener zamiast row.onclick / row.ondblclick
        row.addEventListener('click', () => {
            setSelectedIndex(index);
            if (fileListContainer) fileListContainer.focus();
        });

        row.addEventListener('dblclick', () => {
            if (item.isDirectory) {
                if (filterInput) filterInput.value = '';
                loadDirectory(item.path);
            }
        });

        fileListBody.appendChild(row);
    });
}

function isFileInArchiveFolder(fullPath) {
    if (!fullPath) return false;
    const relPath = getRelativePathFromRoot(fullPath).toLowerCase();
    const parts = relPath.split('\\').map(p => p.trim());
    return parts.includes('archiwum');
}

/**
 * Download selected file securely via authenticated endpoint
 */
async function downloadSelectedFile(filePath) {
    if (!filePath) return;
    try {
        const res = await authenticatedFetch(`/api/fs/raw?path=${encodeURIComponent(filePath)}`);
        if (res.ok) {
            const blob = await res.blob();
            const blobUrl = URL.createObjectURL(blob);
            const a = document.createElement('a');
            a.href = blobUrl;
            const fileName = filePath.split('\\').pop() || 'plik';
            a.download = fileName;
            document.body.appendChild(a);
            a.click();
            document.body.removeChild(a);
            setTimeout(() => URL.revokeObjectURL(blobUrl), 1000);
        } else {
            alert("Nie udało się pobrać pliku (status: " + res.status + ").");
        }
    } catch (err) {
        console.error("Błąd pobierania pliku:", err);
        alert("Błąd podczas pobierania pliku.");
    }
}

// Set Selected Row Index & Trigger Preview
function setSelectedIndex(index) {
    if (!fileListBody) return;
    const rows = fileListBody.querySelectorAll('.file-row');
    rows.forEach(r => r.classList.remove('selected'));

    if (index < 0 || index >= filteredItems.length) {
        selectedIndex = -1;
        currentSelectedPath = null;
        clearPreview();
        return;
    }

    selectedIndex = index;
    const targetRow = rows[index];
    if (targetRow) {
        targetRow.classList.add('selected');
        targetRow.scrollIntoView({ block: 'nearest' });
    }

    const item = filteredItems[selectedIndex];
    currentSelectedPath = item.path;

    const btnArchiveFile = document.getElementById('btn-archive-file');
    const isUserAdmin = currentUser && currentUser.role === 'admin';

    // Update Download & Archive Button Link/Visibility
    if (btnDownloadFile) {
        if (!item.isDirectory) {
            btnDownloadFile.classList.remove('pointer-events-none', 'opacity-40');
            const isInsideArchive = isFileInArchiveFolder(item.path);

            if (isUserAdmin && !isInsideArchive && btnArchiveFile) {
                btnArchiveFile.classList.remove('hidden');
            } else if (btnArchiveFile) {
                btnArchiveFile.classList.add('hidden');
            }
        } else {
            btnDownloadFile.classList.add('pointer-events-none', 'opacity-40');
            if (btnArchiveFile) btnArchiveFile.classList.add('hidden');
        }
    }

    updatePreviewAndMeta(item);
}

// Clear Preview
function clearPreview() {
    if (previewAbortController) {
        previewAbortController.abort();
        previewAbortController = null;
    }
    if (previewFilename) previewFilename.textContent = "Brak zaznaczenia";
    showEmptyPreview("Brak plików do wyświetlenia");
    if (oracleDescContainer) oracleDescContainer.innerHTML = '<div class="text-slate-500 italic">Brak zaznaczonego pliku.</div>';
    if (btnDownloadFile) btnDownloadFile.classList.add('pointer-events-none', 'opacity-40');
    const btnArchiveFile = document.getElementById('btn-archive-file');
    if (btnArchiveFile) btnArchiveFile.classList.add('hidden');
    if (activeMediaObjectUrl) {
        URL.revokeObjectURL(activeMediaObjectUrl);
        activeMediaObjectUrl = null;
    }
}

// QA-FE-6 (S-22): Update Preview and Metadata Pane for selected item z AbortController i weryfikacją currentSelectedPath
async function updatePreviewAndMeta(item) {
    if (previewAbortController) {
        previewAbortController.abort();
    }
    previewAbortController = new AbortController();
    const currentSignal = previewAbortController.signal;
    if (previewFilename) previewFilename.textContent = item.name;

    try {
        const metaRes = await authenticatedFetch(`/api/fs/meta?path=${encodeURIComponent(item.path)}`, { signal: currentSignal });
        if (currentSignal.aborted || item.path !== currentSelectedPath) {
            return;
        }

        let meta = null;
        if (metaRes.ok) {
            meta = await metaRes.json();
        }

        if (currentSignal.aborted || item.path !== currentSelectedPath) {
            return;
        }

        if (item.isDirectory) {
            showEmptyPreview(`Katalog: ${item.name}`);
        } else {
            if (meta) {
                await renderFilePreview(item, meta, currentSignal);
            }
        }

        if (currentSignal.aborted || item.path !== currentSelectedPath) {
            return;
        }

        // FE-1: Sanityzacja opisu Oracle w trybie Fail-Closed
        if (meta && meta.oracleDescriptionHtml && oracleDescContainer) {
            try {
                oracleDescContainer.innerHTML = sanitizeOrFail(meta.oracleDescriptionHtml);
            } catch (err) {
                console.error("Błąd sanityzacji opisu Oracle:", err);
                oracleDescContainer.innerHTML = '<div class="text-slate-500 italic">Błąd podglądu opisu towaru.</div>';
            }
        } else if (oracleDescContainer) {
            oracleDescContainer.innerHTML = '<div class="text-slate-500 italic">Brak danych w bazie SQL.</div>';
        }

    } catch (err) {
        if (err.name === 'AbortError' || currentSignal.aborted) {
            return;
        }
        console.error("Błąd podglądu:", err);
        if (item.path === currentSelectedPath && !item.isDirectory) showEmptyPreview("Błąd podglądu");
    }
}

// Render File Preview Content
async function renderFilePreview(item, meta, signal = null) {
    hideAllPreviews();

    const kind = meta.previewKind;
    const rawUrl = `/api/fs/raw?path=${encodeURIComponent(item.path)}`;

    if (kind === 'docx') {
        await renderWordPreview(rawUrl, signal);
    }
    else if (kind === 'excel') {
        await renderExcelPreview(rawUrl, signal);
    }
    else if (kind === 'image') {
        try {
            const res = await authenticatedFetch(rawUrl, { signal });
            if (signal && signal.aborted) return;
            if (item.path !== currentSelectedPath) return;
            if (!res.ok) {
                showEmptyPreview(`Błąd podglądu obrazu (status ${res.status})`);
                return;
            }
            const blob = await res.blob();
            if (activeMediaObjectUrl) {
                URL.revokeObjectURL(activeMediaObjectUrl);
                activeMediaObjectUrl = null;
            }
            activeMediaObjectUrl = URL.createObjectURL(blob);

            // Obsługa błędu renderowania uszkodzonego pliku graficznego
            previewImg.onerror = () => {
                showEmptyPreview("Błąd ładowania obrazu (plik uszkodzony lub nieobsługiwany format)");
            };

            previewImg.src = activeMediaObjectUrl;
            previewImageContainer.classList.remove('hidden');
        } catch (err) {
            console.error("Błąd podglądu obrazu:", err);
            showEmptyPreview("Błąd podglądu obrazu");
        }
    }
    else if (kind === 'video') {
        try {
            const res = await authenticatedFetch(rawUrl);
            if (!res.ok) {
                showEmptyPreview(`Błąd podglądu wideo (status ${res.status})`);
                return;
            }
            const blob = await res.blob();
            if (activeMediaObjectUrl) {
                URL.revokeObjectURL(activeMediaObjectUrl);
                activeMediaObjectUrl = null;
            }
            activeMediaObjectUrl = URL.createObjectURL(blob);
            previewVideo.src = activeMediaObjectUrl;
            previewVideo.classList.remove('hidden');
            previewMediaContainer.classList.remove('hidden');
        } catch {
            showEmptyPreview("Błąd podglądu wideo");
        }
    }
    else if (kind === 'audio') {
        try {
            const res = await authenticatedFetch(rawUrl);
            if (!res.ok) {
                showEmptyPreview(`Błąd podglądu audio (status ${res.status})`);
                return;
            }
            const blob = await res.blob();
            if (activeMediaObjectUrl) {
                URL.revokeObjectURL(activeMediaObjectUrl);
                activeMediaObjectUrl = null;
            }
            activeMediaObjectUrl = URL.createObjectURL(blob);
            previewAudio.src = activeMediaObjectUrl;
            previewAudio.classList.remove('hidden');
            previewMediaContainer.classList.remove('hidden');
        } catch {
            showEmptyPreview("Błąd podglądu audio");
        }
    }
    else if (kind === 'pdf') {
        try {
            const res = await authenticatedFetch(rawUrl);
            if (!res.ok) {
                showEmptyPreview(`Błąd podglądu PDF (status ${res.status})`);
                return;
            }
            const arrayBuffer = await res.arrayBuffer();
            const blob = new Blob([arrayBuffer], { type: 'application/pdf' });
            if (activeMediaObjectUrl) {
                URL.revokeObjectURL(activeMediaObjectUrl);
                activeMediaObjectUrl = null;
            }
            activeMediaObjectUrl = URL.createObjectURL(blob);
            previewPdfFrame.src = activeMediaObjectUrl;
            previewPdfContainer.classList.remove('hidden');
        } catch (err) {
            console.error("Błąd ładowania podglądu PDF:", err);
            showEmptyPreview("Błąd podglądu PDF");
        }
    }
    else if (kind === 'text' || kind === 'json' || kind === 'csv') {
        try {
            const textRes = await authenticatedFetch(`/api/fs/text?path=${encodeURIComponent(item.path)}`);
            const textData = await textRes.json();

            previewCodeBlock.textContent = textData.content;
            previewCodeBlock.className = getPrismClass(meta.extension);
            if (window.Prism) Prism.highlightElement(previewCodeBlock);

            previewTextContainer.classList.remove('hidden');
        } catch (err) {
            showEmptyPreview("Błąd podglądu");
        }
    }
    else {
        try {
            const textRes = await authenticatedFetch(`/api/fs/text?path=${encodeURIComponent(item.path)}`);
            const textData = await textRes.json();
            previewHexContent.textContent = textData.content;
            previewHexContainer.classList.remove('hidden');
        } catch {
            showEmptyPreview("Błąd podglądu");
        }
    }
}

/**
 * FE-1: Word (.docx) Converter & Renderer via Mammoth.js
 * Fail-Closed: Never displays unsanitized HTML. Displays 'Błąd podglądu' on any error.
 */
async function renderWordPreview(rawUrl, signal = null) {
    try {
        docxRenderedContent.innerHTML = '<div class="text-center text-slate-500 py-10"><i class="fa-solid fa-spinner fa-spin text-2xl mb-2"></i><br>Ładowanie dokumentu Word...</div>';
        previewDocxContainer.classList.remove('hidden');

        const res = await authenticatedFetch(rawUrl);
        const arrayBuffer = await res.arrayBuffer();

        if (typeof mammoth === 'undefined') {
            throw new Error("Biblioteka mammoth.js jest niedostępna.");
        }

        const result = await mammoth.convertToHtml({ arrayBuffer: arrayBuffer });
        if (result && result.value) {
            docxRenderedContent.innerHTML = sanitizeOrFail(result.value, { ALLOWED_URI_REGEXP: /^(?:https?|mailto):/i });
        } else {
            docxRenderedContent.innerHTML = '<div class="text-slate-500 italic p-4 font-mono">Błąd podglądu</div>';
        }
    } catch (err) {
        console.error("Błąd podglądu Word (.docx):", err);
        docxRenderedContent.innerHTML = `<div class="text-slate-400 p-4 font-mono font-bold">Błąd podglądu</div>`;
    }
}

/**
 * FE-1: Excel (.xlsx, .xls) Converter & Renderer via SheetJS
 * Fail-Closed: Never displays unsanitized HTML.
 */
async function renderExcelPreview(rawUrl, signal = null) {
    try {
        excelSheetsBar.innerHTML = '';
        excelTableContainer.innerHTML = '<div class="text-center text-slate-500 py-10"><i class="fa-solid fa-spinner fa-spin text-2xl mb-2"></i><br>Ładowanie arkuszy Excel...</div>';
        previewExcelContainer.classList.remove('hidden');

        const res = await authenticatedFetch(rawUrl);
        const arrayBuffer = await res.arrayBuffer();

        if (typeof XLSX === 'undefined') {
            throw new Error("Biblioteka SheetJS (XLSX) jest niedostępna.");
        }

        currentWorkbook = XLSX.read(arrayBuffer, { type: 'array' });

        if (!currentWorkbook || !currentWorkbook.SheetNames || currentWorkbook.SheetNames.length === 0) {
            excelTableContainer.innerHTML = '<div class="text-slate-500 italic p-4 font-mono">Błąd podglądu</div>';
            return;
        }

        currentWorkbook.SheetNames.forEach((name, idx) => {
            const btn = document.createElement('button');
            btn.className = `px-2.5 py-1 rounded text-xs transition border flex items-center gap-1 ${idx === 0 ? 'bg-emerald-600 text-white font-bold border-emerald-500' : 'bg-slate-800 text-slate-300 hover:bg-slate-700 border-slate-700'}`;
            btn.innerHTML = `<i class="fa-solid fa-table text-[10px]"></i> ${escapeHtml(name)}`;

            // FE-3: Czysty addEventListener zamiast btn.onclick
            btn.addEventListener('click', () => {
                Array.from(excelSheetsBar.children).forEach(c => {
                    c.className = 'px-2.5 py-1 rounded text-xs transition border flex items-center gap-1 bg-slate-800 text-slate-300 hover:bg-slate-700 border-slate-700';
                });
                btn.className = 'px-2.5 py-1 rounded text-xs transition border flex items-center gap-1 bg-emerald-600 text-white font-bold border-emerald-500';
                renderExcelSheet(name);
            });

            excelSheetsBar.appendChild(btn);
        });

        renderExcelSheet(currentWorkbook.SheetNames[0]);

    } catch (err) {
        console.error("Błąd podglądu Excel:", err);
        excelTableContainer.innerHTML = `<div class="text-slate-400 p-4 font-mono font-bold">Błąd podglądu</div>`;
    }
}

// Render specific Excel Sheet into HTML table with strict sanitization
function renderExcelSheet(sheetName) {
    if (!currentWorkbook || !currentWorkbook.Sheets[sheetName]) return;
    try {
        const sheet = currentWorkbook.Sheets[sheetName];
        const htmlTable = XLSX.utils.sheet_to_html(sheet, { header: '', footer: '' });
        excelTableContainer.innerHTML = sanitizeOrFail(htmlTable, { ALLOWED_URI_REGEXP: /^(?:https?|mailto):/i });

        const tableEl = excelTableContainer.querySelector('table');
        if (tableEl) {
            tableEl.className = 'excel-table';
        }
    } catch (err) {
        console.error("Błąd renderowania arkusza:", err);
        excelTableContainer.innerHTML = `<div class="text-slate-400 p-4 font-mono font-bold">Błąd podglądu</div>`;
    }
}

function hideAllPreviews() {
    if (previewEmpty) previewEmpty.classList.add('hidden');
    if (previewTextContainer) previewTextContainer.classList.add('hidden');
    if (previewDocxContainer) previewDocxContainer.classList.add('hidden');
    if (previewExcelContainer) previewExcelContainer.classList.add('hidden');
    if (previewImageContainer) previewImageContainer.classList.add('hidden');
    if (previewImg) {
        previewImg.src = '';
        previewImg.onerror = null;
    }
    if (previewMediaContainer) previewMediaContainer.classList.add('hidden');
    if (previewVideo) {
        previewVideo.classList.add('hidden');
        previewVideo.pause();
        previewVideo.src = '';
    }
    if (previewAudio) {
        previewAudio.classList.add('hidden');
        previewAudio.pause();
        previewAudio.src = '';
    }
    if (previewPdfContainer) previewPdfContainer.classList.add('hidden');
    if (previewPdfFrame) previewPdfFrame.src = 'about:blank';
    if (activeMediaObjectUrl) {
        URL.revokeObjectURL(activeMediaObjectUrl);
        activeMediaObjectUrl = null;
    }
    if (previewHexContainer) previewHexContainer.classList.add('hidden');
}

function showEmptyPreview(msg) {
    hideAllPreviews();
    if (previewEmpty) {
        const span = previewEmpty.querySelector('span');
        if (span) span.textContent = msg;
        previewEmpty.classList.remove('hidden');
    }
}

function getFileIcon(ext) {
    ext = (ext || '').toLowerCase();
    if (['docx', 'doc'].includes(ext)) return '<i class="fa-solid fa-file-word text-blue-500 mr-2"></i>';
    if (['xlsx', 'xls', 'xlsm', 'csv'].includes(ext)) return '<i class="fa-solid fa-file-excel text-emerald-500 mr-2"></i>';
    if (['png', 'jpg', 'jpeg', 'gif', 'webp', 'svg'].includes(ext)) return '<i class="fa-solid fa-file-image text-emerald-400 mr-2"></i>';
    if (['mp4', 'mkv', 'avi', 'mov', 'webm'].includes(ext)) return '<i class="fa-solid fa-file-video text-purple-400 mr-2"></i>';
    if (['mp3', 'wav', 'flac', 'ogg'].includes(ext)) return '<i class="fa-solid fa-file-audio text-pink-400 mr-2"></i>';
    if (ext === 'pdf') return '<i class="fa-solid fa-file-pdf text-red-400 mr-2"></i>';
    if (['zip', 'rar', '7z', 'tar', 'gz'].includes(ext)) return '<i class="fa-solid fa-file-zipper text-amber-500 mr-2"></i>';
    if (['txt', 'md', 'log'].includes(ext)) return '<i class="fa-solid fa-file-lines text-slate-300 mr-2"></i>';
    if (['cs', 'js', 'ts', 'html', 'css', 'json', 'xml', 'py'].includes(ext)) return '<i class="fa-solid fa-file-code text-blue-400 mr-2"></i>';
    return '<i class="fa-solid fa-file text-slate-500 mr-2"></i>';
}

function getPrismClass(ext) {
    ext = (ext || '').toLowerCase().replace('.', '');
    if (ext === 'cs') return 'language-csharp';
    if (ext === 'json') return 'language-json';
    if (ext === 'js' || ext === 'ts') return 'language-javascript';
    if (ext === 'html' || ext === 'xml') return 'language-markup';
    if (ext === 'css') return 'language-css';
    return 'language-none';
}

function formatDate(isoStr) {
    if (!isoStr) return '';
    const d = new Date(isoStr);
    return d.toLocaleString('pl-PL', { year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit' });
}

function escapeHtml(str) {
    if (str === null || str === undefined) return '';
    return String(str)
        .replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;")
        .replace(/"/g, "&quot;").replace(/'/g, "&#39;");
}

/**
 * FE-3 & FE-KEYBINDINGS-1: Set up keyboard navigation listeners
 */
function setupKeyboardNavigation() {
    document.addEventListener('keydown', (e) => {
        const loginOverlay = document.getElementById('login-overlay');
        if (loginOverlay && !loginOverlay.classList.contains('hidden')) {
            return;
        }

        const uploadModal = document.getElementById('upload-modal');
        if (uploadModal && !uploadModal.classList.contains('hidden')) {
            if (e.key === 'Escape') {
                closeUploadModal();
            }
            return;
        }

        const activeTag = document.activeElement ? document.activeElement.tagName : '';
        const isInputFocused = activeTag === 'INPUT' || activeTag === 'TEXTAREA' || activeTag === 'SELECT';

        if (isInputFocused) {
            // FE-KEYBINDINGS-1: Obsługa klawiszy w oknie Oracle Search
            if (document.activeElement === oracleSearchInput) {
                if (e.key === 'Escape') {
                    const dropdown = oracleSearchDropdown || document.getElementById('oracle-search-dropdown') || fastSearchDropdown;
                    if (dropdown) dropdown.classList.add('hidden');
                    oracleSearchInput.blur();
                    if (fileListContainer) fileListContainer.focus();
                    return;
                }
                if (e.key === 'ArrowDown') {
                    e.preventDefault();
                    const dropdown = oracleSearchDropdown || document.getElementById('oracle-search-dropdown') || fastSearchDropdown;
                    if (dropdown && !dropdown.classList.contains('hidden')) {
                        const firstItem = dropdown.querySelector('[role="button"]');
                        if (firstItem) {
                            firstItem.focus();
                            return;
                        }
                    }
                    return;
                }
            }

            // FE-KEYBINDINGS-1: Obsługa klawiszy w oknie File Search (Pliki SMB)
            if (document.activeElement === fileSearchInput || document.activeElement === filterInput) {
                if (e.key === 'Escape') {
                    const dropdown = fastSearchDropdown || document.getElementById('fast-search-dropdown');
                    if (dropdown) dropdown.classList.add('hidden');
                    if (fileSearchInput) fileSearchInput.value = '';
                    if (filterInput) filterInput.value = '';
                    loadDirectory(currentDirectoryData ? currentDirectoryData.currentPath : (addressInput ? addressInput.value : ''));
                    if (fileListContainer) fileListContainer.focus();
                    return;
                }
                // FE-SEARCH-INTERACTION-1: Enter initiates SMB file search and hides dropdown (no hijacking by Oracle)
                if (e.key === 'Enter') {
                    e.preventDefault();
                    const dropdown = oracleSearchDropdown || document.getElementById('oracle-search-dropdown') || fastSearchDropdown;
                    if (dropdown) dropdown.classList.add('hidden');
                    loadDirectory(currentDirectoryData ? currentDirectoryData.currentPath : (addressInput ? addressInput.value : ''));
                    if (fileListContainer) fileListContainer.focus();
                    return;
                }
                // ArrowDown moves focus to suggestions or file list
                if (e.key === 'ArrowDown') {
                    e.preventDefault();
                    const dropdown = fastSearchDropdown || document.getElementById('fast-search-dropdown');
                    if (dropdown && !dropdown.classList.contains('hidden')) {
                        const firstItem = dropdown.querySelector('[role="button"]');
                        if (firstItem) {
                            firstItem.focus();
                            return;
                        }
                    }
                    if (fileListContainer) {
                        fileListContainer.focus();
                        if (filteredItems.length > 0) {
                            setSelectedIndex(selectedIndex >= 0 ? selectedIndex : 0);
                        }
                    }
                    return;
                }
            }
            return;
        }

        // FE-KEYBINDINGS-1: Klawisz / aktywuje wyszukiwanie Oracle ERP
        if (e.key === '/') {
            e.preventDefault();
            if (oracleSearchInput) {
                oracleSearchInput.focus();
                oracleSearchInput.select();
            } else if (filterInput) {
                filterInput.focus();
                filterInput.select();
            }
            return;
        }

        if (e.key === 'Escape') {
            const dropdown = oracleSearchDropdown || document.getElementById('oracle-search-dropdown') || fastSearchDropdown;
            if (dropdown && !dropdown.classList.contains('hidden')) {
                dropdown.classList.add('hidden');
                return;
            }
            if (fileSearchInput && fileSearchInput.value) {
                fileSearchInput.value = '';
                loadDirectory(addressInput ? addressInput.value : '');
                if (fileListContainer) fileListContainer.focus();
                return;
            }
            if (filterInput && filterInput.value) {
                filterInput.value = '';
                loadDirectory(addressInput ? addressInput.value : '');
                if (fileListContainer) fileListContainer.focus();
                return;
            }
        }

        // Arrow Keys Navigation when focused on File List
        if (e.key === 'ArrowDown') {
            e.preventDefault();
            if (selectedIndex < filteredItems.length - 1) {
                setSelectedIndex(selectedIndex + 1);
            }
        }
        else if (e.key === 'ArrowUp') {
            e.preventDefault();
            if (selectedIndex > 0) {
                setSelectedIndex(selectedIndex - 1);
            }
        }
        else if (e.key === 'ArrowRight' || e.key === 'Enter') {
            e.preventDefault();
            if (selectedIndex >= 0 && selectedIndex < filteredItems.length) {
                const item = filteredItems[selectedIndex];
                if (item.isDirectory) {
                    if (fileSearchInput) fileSearchInput.value = '';
                    if (filterInput) filterInput.value = '';
                    loadDirectory(item.path);
                }
            }
        }
        else if (e.key === 'ArrowLeft' || e.key === 'Backspace') {
            e.preventDefault();
            navigateUp();
        }
    });
}

/**
 * FE-2 & FE-3: Main Application Initializer
 * Replaces all inline events with clean addEventListener registrations.
 */
document.addEventListener('DOMContentLoaded', async () => {
    // Cache DOM Elements
    fileListContainer = document.getElementById('file-list-container');
    fileListBody = document.getElementById('file-list-body');
    addressInput = document.getElementById('address-input');
    btnUp = document.getElementById('btn-up');
    btnHome = document.getElementById('btn-home');
    userRoleBadge = document.getElementById('user-role-badge');
    roleLabel = document.getElementById('role-label');

    // Dual Search Elements (FE-UI-DUAL-SEARCH-1)
    oracleSearchInput = document.getElementById('oracle-search-input');
    oracleSearchDropdown = document.getElementById('oracle-search-dropdown');
    oracleSearchResults = document.getElementById('oracle-search-results');
    oracleSearchCount = document.getElementById('oracle-search-count');
    oracleSearchSpinner = document.getElementById('oracle-search-spinner');
    btnOracleSearchIcon = document.getElementById('btn-oracle-search-icon');

    fileSearchInput = document.getElementById('file-search-input');
    fileSearchSpinner = document.getElementById('file-search-spinner');
    btnFileSearchIcon = document.getElementById('btn-file-search-icon');
    chkSubfolders = document.getElementById('chk-subfolders');

    // Compatibility aliases
    filterInput = fileSearchInput || document.getElementById('filter-input');
    fastSearchDropdown = oracleSearchDropdown || document.getElementById('fast-search-dropdown');
    fastSearchResults = oracleSearchResults || document.getElementById('fast-search-results');
    fastSearchCount = oracleSearchCount || document.getElementById('fast-search-count');
    searchSpinner = fileSearchSpinner || oracleSearchSpinner || document.getElementById('search-spinner');

    listStatus = document.getElementById('list-status');
    currentDirDisplay = document.getElementById('current-dir-display');
    previewFilename = document.getElementById('preview-filename');
    btnDownloadFile = document.getElementById('btn-download-file');
    metaContainer = document.getElementById('meta-container');
    oracleDescContainer = document.getElementById('oracle-desc-container');

    colSortName = document.getElementById('col-sort-name');
    colSortCode = document.getElementById('col-sort-code');
    colSortSize = document.getElementById('col-sort-size');
    colSortDate = document.getElementById('col-sort-date');

    previewEmpty = document.getElementById('preview-empty');
    previewTextContainer = document.getElementById('preview-text-container');
    previewCodeBlock = document.getElementById('preview-code-block');
    previewDocxContainer = document.getElementById('preview-docx-container');
    docxRenderedContent = document.getElementById('docx-rendered-content');
    previewExcelContainer = document.getElementById('preview-excel-container');
    excelSheetsBar = document.getElementById('excel-sheets-bar');
    excelTableContainer = document.getElementById('excel-table-container');

    previewImageContainer = document.getElementById('preview-image-container');
    previewImg = document.getElementById('preview-img');
    previewMediaContainer = document.getElementById('preview-media-container');
    previewVideo = document.getElementById('preview-video');
    previewAudio = document.getElementById('preview-audio');
    previewPdfContainer = document.getElementById('preview-pdf-container');
    previewPdfFrame = document.getElementById('preview-pdf-frame');
    previewHexContainer = document.getElementById('preview-hex-container');
    previewHexContent = document.getElementById('preview-hex-content');

    // Register Form & Button Event Listeners (FE-3: Zero onsubmit/onclick in HTML)
    const loginForm = document.getElementById('login-form');
    if (loginForm) {
        loginForm.addEventListener('submit', (e) => {
            e.preventDefault();
            handleLogin();
        });
    }

    const uploadForm = document.getElementById('upload-form');
    if (uploadForm) {
        uploadForm.addEventListener('submit', (e) => {
            e.preventDefault();
            handleUploadSubmit();
        });
    }

    const btnLogout = document.getElementById('btn-logout');
    if (btnLogout) {
        btnLogout.addEventListener('click', () => handleLogout(true));
    }

    const btnUpload = document.getElementById('btn-upload');
    if (btnUpload) {
        btnUpload.addEventListener('click', openUploadModal);
    }

    const btnCloseUploadModal = document.getElementById('btn-close-upload-modal');
    if (btnCloseUploadModal) {
        btnCloseUploadModal.addEventListener('click', closeUploadModal);
    }

    const btnCancelUpload = document.getElementById('btn-cancel-upload');
    if (btnCancelUpload) {
        btnCancelUpload.addEventListener('click', closeUploadModal);
    }

    const btnArchiveFile = document.getElementById('btn-archive-file');
    if (btnArchiveFile) {
        btnArchiveFile.addEventListener('click', handleArchiveFile);
    }

    if (btnDownloadFile) {
        btnDownloadFile.addEventListener('click', async (e) => {
            e.preventDefault();
            if (!currentSelectedPath || selectedIndex < 0 || selectedIndex >= filteredItems.length) return;
            const item = filteredItems[selectedIndex];
            if (item && !item.isDirectory) {
                await downloadSelectedFile(currentSelectedPath);
            }
        });
    }

    // FE-UI-HOME-BTN-1: Przycisk powrotu do katalogu głównego
    if (btnHome) {
        btnHome.addEventListener('click', () => {
            if (fileSearchInput) fileSearchInput.value = '';
            if (filterInput) filterInput.value = '';
            const dropdown = oracleSearchDropdown || document.getElementById('oracle-search-dropdown') || fastSearchDropdown;
            if (dropdown) dropdown.classList.add('hidden');
            loadDirectory('\\');
        });
    }

    if (btnUp) {
        btnUp.addEventListener('click', () => navigateUp());
    }

    // FE-UI-DUAL-SEARCH-1: Okno 1 - Oracle ERP Search z debounced 300 ms
    debouncedSearch = debounce(async (queryText) => {
        const trimmed = (queryText || '').trim();
        if (trimmed.length >= 2) {
            await performOracleSearch(trimmed);
        } else {
            const dropdown = oracleSearchDropdown || document.getElementById('oracle-search-dropdown') || fastSearchDropdown;
            if (dropdown) dropdown.classList.add('hidden');
        }
    }, 300);

    if (oracleSearchInput) {
        oracleSearchInput.addEventListener('input', (e) => {
            debouncedSearch(e.target.value);
        });
    }

    if (btnOracleSearchIcon) {
        btnOracleSearchIcon.addEventListener('click', () => {
            if (oracleSearchInput) {
                oracleSearchInput.focus();
                oracleSearchInput.select();
            }
        });
    }

    // Zamknięcie dropdowna Oracle przy kliknięciu poza nim
    document.addEventListener('click', (e) => {
        const dropdown = oracleSearchDropdown || document.getElementById('oracle-search-dropdown') || fastSearchDropdown;
        if (dropdown && !dropdown.classList.contains('hidden')) {
            const target = e.target;
            const isClickInside = dropdown.contains(target) || 
                                  (oracleSearchInput && oracleSearchInput.contains(target)) || 
                                  (btnOracleSearchIcon && btnOracleSearchIcon.contains(target)) ||
                                  (filterInput && filterInput.contains(target));
            if (!isClickInside) {
                dropdown.classList.add('hidden');
            }
        }
    });

    // FE-UI-DUAL-SEARCH-1: Okno 2 - Klasyczne wyszukiwanie w plikach SMB
    if (fileSearchInput) {
        fileSearchInput.addEventListener('input', (e) => {
            if (chkSubfolders && !chkSubfolders.checked) {
                applyFilter();
            }
        });
    }

    if (btnFileSearchIcon) {
        btnFileSearchIcon.addEventListener('click', () => {
            loadDirectory(currentDirectoryData ? currentDirectoryData.currentPath : (addressInput ? addressInput.value : ''));
        });
    }

    // Obsługa ewentualnego legacy filterInput, jeśli różny od fileSearchInput
    if (filterInput && filterInput !== fileSearchInput && filterInput !== oracleSearchInput) {
        filterInput.addEventListener('input', (e) => {
            debouncedSearch(e.target.value);
            applyFilter();
        });
    }

    const btnSearchIcon = document.getElementById('btn-search-icon');
    if (btnSearchIcon) {
        btnSearchIcon.addEventListener('click', () => {
            const dropdown = oracleSearchDropdown || document.getElementById('oracle-search-dropdown') || fastSearchDropdown;
            if (dropdown) dropdown.classList.add('hidden');
            loadDirectory(currentDirectoryData ? currentDirectoryData.currentPath : (addressInput ? addressInput.value : ''));
        });
    }

    if (chkSubfolders) {
        chkSubfolders.addEventListener('change', () => {
            if (chkSubfolders.checked && ((fileSearchInput && fileSearchInput.value.trim().length > 0) || (filterInput && filterInput.value.trim().length > 0))) {
                loadDirectory(currentDirectoryData ? currentDirectoryData.currentPath : (addressInput ? addressInput.value : ''));
            } else {
                applyFilter();
            }
        });
    }

    setupSortHeaderListeners();
    setupKeyboardNavigation();

    // Check active user session (FE-4)
    checkSession();

    // Load backend configuration & directory
    await loadVersionInfo();
    await loadDirectory('');

    if (fileListContainer) fileListContainer.focus();
});
