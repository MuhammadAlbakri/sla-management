// Enhanced SLA Builder JavaScript with Drag & Drop and Modal Support
// Integrated with existing API structure

(function () {
    'use strict';

    // API helpers from original builder.js
    const apiGet = (p) => api(p);
    const apiPost = (p, body) => api(p, { method: "POST", headers: { "Content-Type": "application/json" },
       body: JSON.stringify(body || {})
    });
    const apiPut = (p, body) => api(p, { method: "PUT", headers: { "Content-Type": "application/json" },
       body: JSON.stringify(body || {})
    });
    const apiDel = (p) => api(p, { method: "DELETE" });

    // State management
    let services = [];
    let clauses = [];
    let kpis = [];
    const picked = { services: [], clauses: [], kpis: [] };
    let currentModalItem = null;

    // Initialize the builder
    document.addEventListener('DOMContentLoaded', function () {
        initializeBuilder();
        setupEventListeners();
        loadLists();
        loadTemplates();
        initializeDragAndDrop();
    });

    function initializeBuilder() {
        console.log('🚀 Enhanced SLA Builder initialized');
        setupDropZone();
        setupSearch();

        // Initialize auto-save
        loadFromLocalStorage();
        startAutoSave();
    }

    function setupEventListeners() {
        // Modal close handlers
        document.addEventListener('click', function (e) {
            if (e.target.classList.contains('modal-overlay')) {
                closeModal();
            }
        });

        // Escape key to close modal
        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape') {
                closeModal();
            }
        });

        // Document action buttons
        document.getElementById('saveTemplateBtn')?.addEventListener('click', saveAsTemplate);
        document.getElementById('createDraftBtn')?.addEventListener('click', createDraft);
        document.getElementById('pdfBtn')?.addEventListener('click', generatePDF);

        // Clear auto-save button
        document.getElementById('clearDraftBtn')?.addEventListener('click', () => {
            if (confirm('Are you sure you want to clear the auto-saved draft?')) {
                clearAutoSave();
                showNotification('Auto-save cleared', 'info');
            }
        });

        // Add service button
        document.getElementById('addServiceBtn')?.addEventListener('click', function () {
            const dropdown = document.getElementById('servicesDropdown');
            if (dropdown && dropdown.value) {
                const selectedOption = dropdown.querySelector(`option[value="${dropdown.value}"]`);
                if (selectedOption) {
                    const service = JSON.parse(selectedOption.getAttribute('data-service'));
                    openServiceModalWithData({
                        id: service.id,
                        name: service.name,
                        unit: service.unit || 'Unit',
                        owner: service.owner,
                        portfolio: service.portfolio
                    });
                }
            }
        });
    }


    function setupDropZone() {
        const dropZone = document.getElementById('dropZone');
        if (!dropZone) return;

        dropZone.addEventListener('dragover', function (e) {
            e.preventDefault();
            dropZone.classList.add('drag-over');
        });

        dropZone.addEventListener('dragleave', function (e) {
            e.preventDefault();
            if (!dropZone.contains(e.relatedTarget)) {
                dropZone.classList.remove('drag-over');
            }
        });

        dropZone.addEventListener('drop', function (e) {
            e.preventDefault();
            dropZone.classList.remove('drag-over');

            const itemData = e.dataTransfer.getData('application/json');
            if (itemData) {
                const item = JSON.parse(itemData);
                handleItemDrop(item);
            }
        });
    }

    function setupSearch() {
        // Services search
        const svcSearch = document.getElementById('svcSearch');
        if (svcSearch) {
            svcSearch.addEventListener('input', function (e) {
                const term = e.target.value.trim().toLowerCase();
                filterServicesDropdown(term);
            });
        }

        // Clauses search
        const clauseSearch = document.getElementById('clauseSearch');
        if (clauseSearch) {
            clauseSearch.addEventListener('input', function (e) {
                loadClauses(e.target.value.trim());
            });
        }

        // KPIs search
        const kpiSearch = document.getElementById('kpiSearch');
        if (kpiSearch) {
            kpiSearch.addEventListener('input', function (e) {
                loadKpis(e.target.value.trim());
            });
        }
    }

    // Load functions using existing API structure
    async function loadServices(term = "") {
        try {
            // Check if user is authenticated first
            const token = localStorage.getItem('token');
            if (!token) {
                console.log('No token found, skipping services load');
                return;
            }

            const qs = new URLSearchParams({ search: term, page: 1, pageSize: 200 });
            const svcs = await api(`/api/services?${qs.toString()}`);
            services = svcs.items || [];
            renderServicesDropdown();
            populatePortfolioFilter();
        } catch (error) {
            console.error('Error loading services:', error);
            showNotification('Error loading services', 'error');
        }
    }

    function renderServicesDropdown() {
        const dropdown = document.getElementById('servicesDropdown');
        if (!dropdown) return;

        dropdown.innerHTML = '';

        if (services.length === 0) {
            dropdown.innerHTML = '<option value="">No services found</option>';
            return;
        }

        // Group services by portfolio
        const portfolios = {};
        services.forEach(service => {
            const portfolio = service.portfolio || 'Other';
            if (!portfolios[portfolio]) {
                portfolios[portfolio] = [];
            }
            portfolios[portfolio].push(service);
        });

        // Add services grouped by portfolio
        Object.keys(portfolios).sort().forEach(portfolio => {
            // Add portfolio header
            const portfolioOption = document.createElement('option');
            portfolioOption.textContent = `── ${portfolio} ──`;
            portfolioOption.disabled = true;
            portfolioOption.setAttribute('data-portfolio', portfolio);
            dropdown.appendChild(portfolioOption);

            // Add services in this portfolio
            portfolios[portfolio].forEach(service => {
                const option = document.createElement('option');
                option.value = service.id;
                option.textContent = `  ${service.name}`;
                option.setAttribute('data-service', JSON.stringify(service));
                dropdown.appendChild(option);
            });
        });

        // Enable/disable add button based on selection
        dropdown.addEventListener('change', function () {
            const addBtn = document.getElementById('addServiceBtn');
            if (addBtn) {
                addBtn.disabled = !this.value;
            }
        });
    }

    function populatePortfolioFilter() {
        const filter = document.getElementById('portfolioFilter');
        if (!filter) return;

        // Get unique portfolios
        const portfolios = [...new Set(services.map(s => s.portfolio || 'Other'))].sort();

        // Clear existing options except "All Portfolios"
        filter.innerHTML = '<option value="">All Portfolios</option>';

        portfolios.forEach(portfolio => {
            const option = document.createElement('option');
            option.value = portfolio;
            option.textContent = portfolio;
            filter.appendChild(option);
        });

        // Add filter functionality
        filter.addEventListener('change', function () {
            filterServicesByPortfolio(this.value);
        });
    }

    function filterServicesDropdown(searchTerm) {
        const dropdown = document.getElementById('servicesDropdown');
        if (!dropdown) return;

        const options = dropdown.querySelectorAll('option');
        let hasVisibleServices = false;

        options.forEach(option => {
            if (option.hasAttribute('data-portfolio')) {
                // Portfolio header - will be shown/hidden based on whether it has visible services
                option.style.display = 'none'; // Initially hide, will show if has visible services
            } else if (option.hasAttribute('data-service')) {
                // Service option
                const service = JSON.parse(option.getAttribute('data-service'));
                const serviceName = service.name.toLowerCase();
                const serviceOwner = (service.owner || '').toLowerCase();

                if (!searchTerm || serviceName.includes(searchTerm) || serviceOwner.includes(searchTerm)) {
                    option.style.display = '';
                    hasVisibleServices = true;

                    // Show the portfolio header for this service
                    const portfolio = service.portfolio || 'Other';
                    const portfolioHeader = dropdown.querySelector(`option[data-portfolio="${portfolio}"]`);
                    if (portfolioHeader) {
                        portfolioHeader.style.display = '';
                    }
                } else {
                    option.style.display = 'none';
                }
            }
        });

        // If no services match, show a "no results" message
        if (!hasVisibleServices && searchTerm) {
            dropdown.innerHTML = '<option value="">No services found matching your search</option>';
        } else if (!hasVisibleServices && !searchTerm) {
            renderServicesDropdown(); // Reload all services
        }
    }

    function filterServicesByPortfolio(portfolio) {
        const dropdown = document.getElementById('servicesDropdown');
        if (!dropdown) return;

        const options = dropdown.querySelectorAll('option');
        options.forEach(option => {
            if (option.hasAttribute('data-portfolio')) {
                // Portfolio header
                if (!portfolio || option.getAttribute('data-portfolio') === portfolio) {
                    option.style.display = '';
                } else {
                    option.style.display = 'none';
                }
            } else if (option.hasAttribute('data-service')) {
                // Service option
                const service = JSON.parse(option.getAttribute('data-service'));
                const servicePortfolio = service.portfolio || 'Other';
                if (!portfolio || servicePortfolio === portfolio) {
                    option.style.display = '';
                } else {
                    option.style.display = 'none';
                }
            }
        });
    }
    // put this ABOVE loadClauses() to be extra safe
    function renderClauses() {
        const container = document.getElementById('clauses');
        if (!container) return;

        container.innerHTML = '';
        clauses.forEach(clause => {
            const item = createClauseItem(clause);
            container.appendChild(item);
        });
    }
    // ensure global visibility even if order/scope changes
    window.renderClauses = renderClauses;

    async function loadSbus() {
        try {
            const sbus = await api("/api/sbus"); // make sure you have an SBU controller endpoint
            const dropdown = document.getElementById("sbuId");
            dropdown.innerHTML = '<option value="">Select SBU...</option>';

            sbus.forEach(s => {
                const option = document.createElement("option");
                option.value = s.id;
                option.textContent = s.name;
                dropdown.appendChild(option);
            });
        } catch (err) {
            console.error("Error loading SBUs", err);
        }
    }

    // call it on DOM load
    document.addEventListener("DOMContentLoaded", loadSbus);


    async function loadClauses(term = "") {
        try {
            const qs = new URLSearchParams({ search: term, page: 1, pageSize: 50 });
            const cls = await api(`/api/clauses?${qs.toString()}`);
            clauses = cls.items || [];
            renderClauses();
        } catch (error) {
            console.error('Error loading clauses:', error);
            showNotification('Error loading clauses', 'error');
        }
    }

    async function loadKpis(term = "") {
        try {
            const qs = new URLSearchParams({ search: term });
            const kpiData = await api(`/api/kpitypes?${qs.toString()}`);
            kpis = kpiData || [];
            renderKpis();
        } catch (error) {
            console.error('Error loading KPIs:', error);
            showNotification('Error loading KPIs', 'error');
        }
    }

    async function loadLists() {
        await Promise.all([loadServices(""), loadClauses(""), loadKpis("")]);
        setTimeout(() => {
            loadServices();
            loadClauses();
            loadKpis();
        }, 500);
    }

    async function loadTemplates() {
        try {
            const templates = await api('/api/templates');
            const select = document.getElementById('templateSelect');
            if (select) {
                // Keep the first option "-- Start from scratch --"
                // Add template options
                templates.forEach(t => {
                    const option = document.createElement('option');
                    option.value = t.id;
                    option.textContent = t.name;
                    option.setAttribute('data-template', JSON.stringify(t));
                    select.appendChild(option);
                });

                // Add change event listener
                select.addEventListener('change', applyTemplate);
            }
        } catch (error) {
            console.error('Error loading templates:', error);
            showNotification('Error loading templates', 'error');
        }
    }

    function applyTemplate() {
        const select = document.getElementById('templateSelect');
        if (!select.value) {
            // User selected "-- Start from scratch --", clear everything
            picked.services = [];
            picked.clauses = [];
            picked.kpis = [];
            renderPicked();
            updateCounts();
            return;
        }

        const option = select.querySelector(`option[value="${select.value}"]`);
        if (!option) return;

        const template = JSON.parse(option.getAttribute('data-template'));
        const def = JSON.parse(template.jsonDefinition);

        // Clear current selections
        picked.services = [];
        picked.clauses = [];
        picked.kpis = [];

        // Apply template data
        if (def.services && Array.isArray(def.services)) {
            picked.services = def.services;
        }
        if (def.clauses && Array.isArray(def.clauses)) {
            picked.clauses = def.clauses;
        }
        if (def.kpis && Array.isArray(def.kpis)) {
            picked.kpis = def.kpis;
        }

        // Update the UI
        renderPicked();
        updateCounts();
        showNotification(`Template "${template.name}" applied successfully`, 'success');
    }

    function renderServices() {
        const container = document.getElementById('services');
        if (!container) return;

        container.innerHTML = '';

        services.forEach(service => {
            const item = createServiceItem(service);
            container.appendChild(item);
        });
    }

    function createServiceItem(service) {
        const item = document.createElement('div');
        item.className = 'item';
        item.draggable = true;

        item.innerHTML = `
            <div class="item-info">
                <div class="item-name">${service.name}</div>
                <div class="item-desc">${service.owner || 'No owner'}</div>
            </div>
            <button class="item-action" onclick="openServiceModal(${service.id})">Add</button>
        `;

        // Drag event handlers
        item.addEventListener('dragstart', function (e) {
            const itemData = {
                type: 'service',
                id: service.id,
                name: service.name,
                unit: service.unit || 'Unit',
                owner: service.owner
            };
            e.dataTransfer.setData('application/json', JSON.stringify(itemData));
            item.style.opacity = '0.5';
        });

        item.addEventListener('dragend', function (e) {
            item.style.opacity = '1';
        });

        return item;
    }

    function createClauseItem(clause) {
        const item = document.createElement('div');
        item.className = 'item';
        item.draggable = true;

        const preview = (clause.body || '').replace(/\s+/g, ' ').trim();
        const snippet = preview.length > 200 ? preview.slice(0, 200) + '…' : preview;

        item.innerHTML = `
        <div class="item-info">
            <div class="item-name">${clause.title}</div>
            <div class="item-desc">${snippet || `[${clause.category || 'No category'}]`}</div>
        </div>
        <button class="item-action" onclick="addClauseToSLA(${clause.id})">Add</button>
    `;

        item.addEventListener('dragstart', function (e) {
            const itemData = {
                type: 'clause',
                id: clause.id,
                title: clause.title,
                category: clause.category,
                body: clause.body || ''
            };
            e.dataTransfer.setData('application/json', JSON.stringify(itemData));
            item.style.opacity = '0.5';
        });
        item.addEventListener('dragend', () => item.style.opacity = '1');

        return item;
    }

    window.addClauseToSLA = function (clauseId) {
        const clause = clauses.find(c => c.id === clauseId);
        if (!clause) return;

        addClauseToSLADirect({
            id: clause.id,
            title: clause.title,
            category: clause.category,
            body: clause.body || ''
        });
    };


    function renderKpis() {
        const container = document.getElementById('kpis');
        if (!container) return;

        container.innerHTML = '';

        kpis.forEach(kpi => {
            const item = createKpiItem(kpi);
            container.appendChild(item);
        });
    }

    function createKpiItem(kpi) {
        const item = document.createElement('div');
        item.className = 'item';
        item.draggable = true;

        item.innerHTML = `
            <div class="item-info">
                <div class="item-name">${kpi.code} — ${kpi.name}</div>
                <div class="item-desc">Unit: ${kpi.unit || 'N/A'}</div>
            </div>
            <button class="item-action" onclick="openKpiModal(${kpi.id})">Add</button>
        `;

        // Drag event handlers
        item.addEventListener('dragstart', function (e) {
            const itemData = {
                type: 'kpi',
                id: kpi.id,
                code: kpi.code,
                name: kpi.name,
                unit: kpi.unit,
                defaultTarget: kpi.defaultTarget
            };
            e.dataTransfer.setData('application/json', JSON.stringify(itemData));
            item.style.opacity = '0.5';
        });

        item.addEventListener('dragend', function (e) {
            item.style.opacity = '1';
        });

        return item;
    }

    function handleItemDrop(item) {
        switch (item.type) {
            case 'service':
                openServiceModalWithData(item);
                break;
            case 'clause':
                addClauseToSLADirect(item);
                break;
            case 'kpi':
                openKpiModalWithData(item);
                break;
        }
    }

    // Modal functions
    window.openServiceModal = function (serviceId) {
        const service = services.find(s => s.id === serviceId);
        if (!service) return;

        openServiceModalWithData({
            id: service.id,
            name: service.name,
            unit: service.unit || 'Unit',
            owner: service.owner
        });
    };

    function openServiceModalWithData(serviceData) {
        currentModalItem = serviceData;

        document.getElementById('modalServiceName').value = serviceData.name;
        document.getElementById('modalQuantity').value = 1;
        document.getElementById('modalUnit').value = serviceData.unit || 'Unit';

        showModal('serviceModal');
    }

    window.openKpiModal = function (kpiId) {
        const kpi = kpis.find(k => k.id === kpiId);
        if (!kpi) return;

        openKpiModalWithData({
            id: kpi.id,
            code: kpi.code,
            name: kpi.name,
            unit: kpi.unit,
            defaultTarget: kpi.defaultTarget
        });
    };

    function openKpiModalWithData(kpiData) {
        currentModalItem = kpiData;

        document.getElementById('modalKpiName').value = `${kpiData.code} — ${kpiData.name}`;
        document.getElementById('modalTarget').value = kpiData.defaultTarget || '';
        document.getElementById('modalWindow').value = 'monthly';
        document.getElementById('modalPenalty').value = '';

        showModal('kpiModal');
    }

    function showModal(modalId) {
        const modal = document.getElementById(modalId);
        if (modal) {
            modal.classList.add('active');
            document.body.style.overflow = 'hidden';
        }
    }

    window.closeModal = function () {
        const modals = document.querySelectorAll('.modal-overlay');
        modals.forEach(modal => {
            modal.classList.remove('active');
        });
        document.body.style.overflow = '';
        currentModalItem = null;
    };

    window.addServiceToSLA = function () {
        if (!currentModalItem) return;

        const quantity = parseInt(document.getElementById('modalQuantity').value) || 1;
        const unit = document.getElementById('modalUnit').value;

        if (quantity <= 0) {
            showNotification('Quantity must be > 0', 'error');
            return;
        }

        const serviceToAdd = {
            serviceId: currentModalItem.id,
            name: currentModalItem.name,
            unit: unit,
            quantity: quantity
        };

        // Check if already exists
        if (picked.services.find(s => s.serviceId === serviceToAdd.serviceId)) {
            showNotification('Service already added to SLA', 'warning');
            closeModal();
            return;
        }

        picked.services.push(serviceToAdd);
        renderPicked();
        updateCounts();
        closeModal();
        showNotification(`Added ${serviceToAdd.name} to SLA`, 'success');
    };

    window.addKpiToSLA = function () {
        if (!currentModalItem) return;

        const target = parseFloat(document.getElementById('modalTarget').value);

        if (!target || target <= 0) {
            showNotification('Please enter a valid target value', 'error');
            return;
        }

        const kpiToAdd = {
            id: currentModalItem.id,
            code: currentModalItem.code,
            name: currentModalItem.name,
            unit: currentModalItem.unit,
            target: target
        };

        // Check if already exists
        if (picked.kpis.find(k => k.id === kpiToAdd.id)) {
            showNotification('KPI already added to SLA', 'warning');
            closeModal();
            return;
        }

        picked.kpis.push(kpiToAdd);
        renderPicked();
        updateCounts();
        closeModal();
        showNotification(`Added ${kpiToAdd.code} to SLA`, 'success');
    };

    window.addClauseToSLA = function (clauseId) {
        const clause = clauses.find(c => c.id === clauseId);
        if (!clause) return;

        addClauseToSLADirect({
            id: clause.id,
            title: clause.title,
            category: clause.category,
            body: clause.body || ''
        });
    };

    function addClauseToSLADirect(clauseData) {
        if (picked.clauses.find(c => c.id === clauseData.id)) {
            showNotification('Clause already added to SLA', 'warning');
            return;
        }
        picked.clauses.push({
            id: clauseData.id,
            title: clauseData.title,
            category: clauseData.category,
            body: clauseData.body || ''
        });
        renderPicked();
        updateCounts();
        showNotification(`Added ${clauseData.title} to SLA`, 'success');
    }


    function renderPicked() {
        // Render services
        const svcContainer = document.getElementById('pickedServices');
        if (svcContainer) {
            svcContainer.innerHTML = '';
            picked.services.forEach((service, index) => {
                const item = document.createElement('div');
                item.className = 'selected-item draggable';
                item.setAttribute('draggable', 'true');
                item.dataset.index = index;
                item.innerHTML = `
                <span class="drag-handle">⋮⋮</span>
                <div class="selected-item-info">
                    <div class="selected-item-name">${service.name}</div>
                    <div class="selected-item-details">Quantity: ${service.quantity} ${service.unit}</div>
                </div>
                <button class="remove-btn" onclick="removeService(${service.serviceId})">Remove</button>
            `;
                svcContainer.appendChild(item);
            });
        }

        // Render clauses
        const clauseContainer = document.getElementById('pickedClauses');
        if (clauseContainer) {
            clauseContainer.innerHTML = '';
            picked.clauses.forEach((clause, index) => {
                const item = document.createElement('div');
                item.className = 'selected-item draggable';
                item.setAttribute('draggable', 'true');
                item.dataset.index = index;
                item.innerHTML = `
                <span class="drag-handle">⋮⋮</span>
                <div class="selected-item-info">
                    <div class="selected-item-name">
                        ${clause.title} <span style="opacity:.6">[${clause.category || 'No category'}]</span>
                    </div>
                    <div class="selected-item-details">${clause.body || ''}</div>
                </div>
                <button class="remove-btn" onclick="removeClause(${clause.id})">Remove</button>
            `;
                clauseContainer.appendChild(item);
            });
        }

        // Render KPIs
        const kpiContainer = document.getElementById('pickedKpis');
        if (kpiContainer) {
            kpiContainer.innerHTML = '';
            picked.kpis.forEach((kpi, index) => {
                const item = document.createElement('div');
                item.className = 'selected-item draggable';
                item.setAttribute('draggable', 'true');
                item.dataset.index = index;
                item.innerHTML = `
                <span class="drag-handle">⋮⋮</span>
                <div class="selected-item-info">
                    <div class="selected-item-name">${kpi.code} — ${kpi.name}</div>
                    <div class="selected-item-details">Target: ${kpi.target} ${kpi.unit || ''}</div>
                </div>
                <button class="remove-btn" onclick="removeKpi(${kpi.id})">Remove</button>
            `;
                kpiContainer.appendChild(item);
            });
        }

        // Initialize drag and drop after rendering
        setTimeout(() => initializeDragAndDrop(), 100);
    }

    window.removeService = function (serviceId) {
        picked.services = picked.services.filter(s => s.serviceId !== serviceId);
        renderPicked();
        updateCounts();
        showNotification('Service removed from SLA', 'info');
    };

    window.removeClause = function (clauseId) {
        picked.clauses = picked.clauses.filter(c => c.id !== clauseId);
        renderPicked();
        updateCounts();
        showNotification('Clause removed from SLA', 'info');
    };

    window.removeKpi = function (kpiId) {
        picked.kpis = picked.kpis.filter(k => k.id !== kpiId);
        renderPicked();
        updateCounts();
        showNotification('KPI removed from SLA', 'info');
    };

    // ============ Drag & Drop Functionality ============

    function enableDragAndDrop(containerSelector, itemsArray) {
        const container = document.querySelector(containerSelector);
        if (!container) return;

        let draggedElement = null;
        let draggedIndex = null;

        // Add drag event listeners to all draggable items
        const items = container.querySelectorAll('.draggable');
        items.forEach((item, index) => {
            item.setAttribute('draggable', 'true');
            item.dataset.index = index;

            item.addEventListener('dragstart', (e) => {
                draggedElement = item;
                draggedIndex = parseInt(item.dataset.index);
                item.classList.add('dragging');
                e.dataTransfer.effectAllowed = 'move';
                e.dataTransfer.setData('text/html', item.innerHTML);
            });

            item.addEventListener('dragend', (e) => {
                item.classList.remove('dragging');
                // Remove all drag-over classes
                items.forEach(i => i.classList.remove('drag-over'));
            });

            item.addEventListener('dragover', (e) => {
                e.preventDefault();
                e.dataTransfer.dropEffect = 'move';

                if (item !== draggedElement) {
                    item.classList.add('drag-over');
                }
            });

            item.addEventListener('dragleave', (e) => {
                item.classList.remove('drag-over');
            });

            item.addEventListener('drop', (e) => {
                e.preventDefault();
                e.stopPropagation();

                item.classList.remove('drag-over');

                if (draggedElement && item !== draggedElement) {
                    const dropIndex = parseInt(item.dataset.index);

                    // Reorder the array
                    const [movedItem] = itemsArray.splice(draggedIndex, 1);
                    itemsArray.splice(dropIndex, 0, movedItem);

                    // Re-render
                    renderPicked();

                    // Re-enable drag and drop after re-render
                    setTimeout(() => enableDragAndDrop(containerSelector, itemsArray), 100);
                }
            });
        });
    }

    function initializeDragAndDrop() {
        enableDragAndDrop('#pickedServices', picked.services);
        enableDragAndDrop('#pickedClauses', picked.clauses);
        enableDragAndDrop('#pickedKpis', picked.kpis);
    }

    // ============ Auto-save Functionality ============

    let autoSaveTimer = null;
    const AUTO_SAVE_INTERVAL = 30000; // 30 seconds

    function saveToLocalStorage() {
        const draft = {
            sbuId: document.getElementById('sbuId')?.value || '',
            title: document.getElementById('title')?.value || '',
            services: picked.services,
            clauses: picked.clauses,
            kpis: picked.kpis,
            timestamp: new Date().toISOString()
        };

        localStorage.setItem('sla_draft_autosave', JSON.stringify(draft));
        console.log('Auto-saved draft at', new Date().toLocaleTimeString());
    }

    function loadFromLocalStorage() {
        const saved = localStorage.getItem('sla_draft_autosave');
        if (!saved) return false;

        try {
            const draft = JSON.parse(saved);

            // Check if draft is recent (less than 24 hours old)
            const savedTime = new Date(draft.timestamp);
            const now = new Date();
            const hoursDiff = (now - savedTime) / (1000 * 60 * 60);

            if (hoursDiff > 24) {
                // Draft is too old, discard it
                localStorage.removeItem('sla_draft_autosave');
                return false;
            }

            // Ask user if they want to restore
            const restore = confirm(
                `Found an auto-saved draft from ${savedTime.toLocaleString()}.\n\n` +
                `Title: "${draft.title || '(untitled)'}"\n` +
                `Services: ${draft.services?.length || 0}\n` +
                `Clauses: ${draft.clauses?.length || 0}\n` +
                `KPIs: ${draft.kpis?.length || 0}\n\n` +
                `Do you want to restore this draft?`
            );

            if (restore) {
                // Restore the draft
                if (draft.sbuId) {
                    const sbuSelect = document.getElementById('sbuId');
                    if (sbuSelect) sbuSelect.value = draft.sbuId;
                }

                if (draft.title) {
                    const titleInput = document.getElementById('title');
                    if (titleInput) titleInput.value = draft.title;
                }

                picked.services = draft.services || [];
                picked.clauses = draft.clauses || [];
                picked.kpis = draft.kpis || [];

                renderPicked();

                showNotification('Draft restored successfully!', 'success');
                return true;
            } else {
                // User declined, remove the saved draft
                localStorage.removeItem('sla_draft_autosave');
                return false;
            }

        } catch (error) {
            console.error('Error loading auto-saved draft:', error);
            localStorage.removeItem('sla_draft_autosave');
            return false;
        }
    }

    function startAutoSave() {
        // Clear any existing timer
        if (autoSaveTimer) {
            clearInterval(autoSaveTimer);
        }

        // Start auto-save timer
        autoSaveTimer = setInterval(() => {
            // Only auto-save if there's content
            if (picked.services.length > 0 || picked.clauses.length > 0 || picked.kpis.length > 0) {
                saveToLocalStorage();
            }
        }, AUTO_SAVE_INTERVAL);
    }

    function stopAutoSave() {
        if (autoSaveTimer) {
            clearInterval(autoSaveTimer);
            autoSaveTimer = null;
        }
    }

    function clearAutoSave() {
        localStorage.removeItem('sla_draft_autosave');
        console.log('Auto-save cleared');
    }

    // Save on page unload
    window.addEventListener('beforeunload', (e) => {
        if (picked.services.length > 0 || picked.clauses.length > 0 || picked.kpis.length > 0) {
            saveToLocalStorage();
        }
    });


    function updateCounts() {
        const servicesCount = document.getElementById('servicesCount');
        const clausesCount = document.getElementById('clausesCount');
        const kpisCount = document.getElementById('kpisCount');

        if (servicesCount) servicesCount.textContent = picked.services.length;
        if (clausesCount) clausesCount.textContent = picked.clauses.length;
        if (kpisCount) kpisCount.textContent = picked.kpis.length;
    }

    // --- SBU sync between header (localStorage) and the page dropdown ---
    (function syncSbu() {
        const ddl = document.getElementById('sbuId');
        const current = localStorage.getItem('sbuId');
        if (ddl) {
            if (current) ddl.value = current;
            ddl.addEventListener('change', () => {
                localStorage.setItem('sbuId', ddl.value);
            });
        }
    })();


    // Draft creation using existing API structure
    async function createDraft() {
        // Clear old draft id to avoid stale PDFs
        localStorage.removeItem("lastSlaId");

        const sbuId = Number(localStorage.getItem('sbuId') || document.getElementById('sbuId')?.value);
        const title = document.getElementById('title')?.value.trim();

        if (!sbuId || !title) {
            showNotification('SBU ID and Title required', 'error');
            return;
        }

        if (picked.services.length === 0 && picked.clauses.length === 0 && picked.kpis.length === 0) {
            showNotification('Please add at least one item to the SLA', 'error');
            return;
        }

        showLoading('Creating SLA draft...'); // ADD THIS

        try {
            // 1) Create draft
            console.log('Creating SLA with:', { sbuId, title });
            console.log('X-SBU header:', String(sbuId));

            const created = await api("/api/slas", {
                method: "POST",
                headers: {
                    "Content-Type": "application/json",
                    "X-SBU": String(sbuId)
                },
                body: JSON.stringify({ sbuId, title })
            });

            // 2) Add services
            if (picked.services.length > 0) {
                showLoading(`Adding ${picked.services.length} services...`); // UPDATE PROGRESS
            }
            for (const s of picked.services) {
                await api(`/api/slas/${created.id}/services`, {
                    method: "POST",
                    headers: {
                        "Content-Type": "application/json",
                        "X-SBU": String(sbuId)
                    },
                    body: JSON.stringify({
                        serviceId: s.serviceId,
                        quantity: s.quantity,
                        unit: s.unit
                    })
                });
            }

            // 3) Add clauses
            if (picked.clauses.length > 0) {
                showLoading(`Adding ${picked.clauses.length} clauses...`); // UPDATE PROGRESS
            }
            for (const c of picked.clauses) {
                await api(`/api/slas/${created.id}/clauses`, {
                    method: "POST",
                    headers: {
                        "Content-Type": "application/json",
                        "X-SBU": String(sbuId)
                    },
                    body: JSON.stringify({ clauseId: c.id })
                });
            }

            // 4) Add KPIs
            if (picked.kpis.length > 0) {
                showLoading(`Adding ${picked.kpis.length} KPIs...`); // UPDATE PROGRESS
            }
            for (const k of picked.kpis) {
                await api(`/api/slas/${created.id}/kpis`, {
                    method: "POST",
                    headers: {
                        "Content-Type": "application/json",
                        "X-SBU": String(sbuId)
                    },
                    body: JSON.stringify({
                        kpiTypeId: k.id,
                        target: k.target
                    })
                });
            }

            // Save last SLA id for PDF generation
            localStorage.setItem("lastSlaId", String(created.id));

            hideLoading(); 
            clearAutoSave();
            showNotification(`Draft created successfully (SLA #${created.id})`, 'success');

        } catch (error) {
            console.error('Error creating draft:', error);
            hideLoading(); 
            showNotification('Error creating draft. Please try again.', 'error');
        }
    }


    async function generatePDF() {
        const slaId = localStorage.getItem("lastSlaId");
        if (!slaId) {
            showNotification('No SLA ID found. Please create a draft first.', 'error');
            return;
        }

        try {
            // 1) Ask backend to create the PDF
            const r = await api(`/api/slas/${slaId}/pdf`, {
                method: "POST",
                headers: {
                    "Content-Type": "application/json",
                    "X-SBU": String(localStorage.getItem('sbuId') || "")
                }
            });
            const fileId = r?.fileId || r?.id;
            if (!fileId) throw new Error('PDF generation returned no file id');

            // 2) Download the file WITH the JWT, then open a blob URL
            const token = localStorage.getItem('token') || '';
            const resp = await fetch(`/api/files/${fileId}`, {
                headers: { 'Authorization': `Bearer ${token}` }
            });
            if (!resp.ok) {
                throw new Error(`Download failed: ${resp.status}`);
            }
            const blob = await resp.blob();
            const url = URL.createObjectURL(blob);
            window.open(url, '_blank');

            // Cleanup later
            setTimeout(() => URL.revokeObjectURL(url), 60000);

            showNotification('PDF generated successfully!', 'success');
        } catch (error) {
            console.error('Error generating PDF:', error);
            showNotification('Error generating PDF. Please try again.', 'error');
        }
    }

    async function saveAsTemplate() {
        // Validate that there's something to save
        if (picked.services.length === 0 && picked.clauses.length === 0 && picked.kpis.length === 0) {
            showNotification('Please add at least one item before saving as template', 'error');
            return;
        }

        // Prompt for template name
        const name = prompt('Enter template name:');
        if (!name || name.trim() === '') {
            showNotification('Template name is required', 'warning');
            return;
        }

        // Optional: Prompt for description
        const description = prompt('Enter template description (optional):') || '';

        // Build the JSON definition
        const jsonDefinition = JSON.stringify({
            services: picked.services,
            clauses: picked.clauses,
            kpis: picked.kpis
        });

        try {
            showNotification('Saving template...', 'info');

            await api('/api/templates', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json'
                },
                body: JSON.stringify({
                    name: name.trim(),
                    description: description.trim(),
                    jsonDefinition
                })
            });

            showNotification(`Template "${name}" saved successfully!`, 'success');

            // Reload templates to include the new one
            await loadTemplates();

        } catch (error) {
            console.error('Error saving template:', error);
            if (error.message && error.message.includes('409')) {
                showNotification('A template with this name already exists', 'error');
            } else {
                showNotification('Error saving template. Please try again.', 'error');
            }
        }
    }

    function showNotification(message, type = 'info') {
        // Create notification element
        const notification = document.createElement('div');
        notification.className = `notification notification-${type}`;
        notification.style.cssText = `
            position: fixed;
            top: 20px;
            right: 20px;
            padding: 1rem 1.5rem;
            border-radius: 0.5rem;
            color: white;
            font-weight: 600;
            z-index: 10000;
            transform: translateX(100%);
            transition: transform 0.3s ease;
            max-width: 400px;
        `;

        // Set background color based on type
        switch (type) {
            case 'success':
                notification.style.backgroundColor = '#10b981';
                break;
            case 'error':
                notification.style.backgroundColor = '#ef4444';
                break;
            case 'warning':
                notification.style.backgroundColor = '#f59e0b';
                break;
            default:
                notification.style.backgroundColor = '#3b82f6';
        }

        notification.textContent = message;
        document.body.appendChild(notification);

        // Animate in
        setTimeout(() => {
            notification.style.transform = 'translateX(0)';
        }, 100);

        // Remove after 4 seconds
        setTimeout(() => {
            notification.style.transform = 'translateX(100%)';
            setTimeout(() => {
                if (document.body.contains(notification)) {
                    document.body.removeChild(notification);
                }
            }, 300);
        }, 4000);
    }

})();

