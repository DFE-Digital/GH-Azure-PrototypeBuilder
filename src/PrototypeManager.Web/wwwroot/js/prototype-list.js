(() => {
    const searchInput = document.getElementById("prototype-list-search");
    const statusFilters = Array.from(document.querySelectorAll("[data-status-filter]"));
    const countElement = document.getElementById("prototype-list-count");
    const emptyResults = document.getElementById("prototype-list-empty-results");
    const clearFiltersButton = document.getElementById("prototype-list-clear-filters");
    const appList = document.getElementById("prototype-app-list");
    if (!searchInput || statusFilters.length === 0 || !appList) {
        return;
    }

    const snapshotUrl = appList.dataset.snapshotUrl || "";
    const pollIntervalMs = Number(appList.dataset.pollIntervalMs || "3000");
    let activeFilter = "all";
    let pollTimer = null;
    let lastSignature = "";

    const normalise = (value) => value.trim().toLowerCase();

    const escapeHtml = (value) => String(value ?? "")
        .replaceAll("&", "&amp;")
        .replaceAll("<", "&lt;")
        .replaceAll(">", "&gt;")
        .replaceAll('"', "&quot;")
        .replaceAll("'", "&#39;");

    const getRows = () => Array.from(appList.querySelectorAll(".dfe-c-fe-app-row"));

    const getFilterValue = (button) =>
        (button.getAttribute("data-status-filter") || "all").toLowerCase();

    const setActiveFilter = (filter) => {
        activeFilter = filter;

        statusFilters.forEach((button) => {
            const isActive = getFilterValue(button) === filter;
            button.classList.toggle("dfe-c-fe-filter-chip--active", isActive);
            button.setAttribute("aria-pressed", isActive ? "true" : "false");
        });
    };

    const matchesQuery = (searchText, query) => {
        if (!query) {
            return true;
        }

        const tokens = query.split(/\s+/).filter(Boolean);
        return tokens.every((token) => searchText.includes(token));
    };

    const resetMenuPosition = (menu) => {
        menu.style.top = "";
        menu.style.left = "";
        menu.style.right = "";
        menu.style.minWidth = "";
    };

    const resetCopyButton = (button) => {
        const label = button.getAttribute("data-copy-label") || "Copy repo URL (clone)";
        button.textContent = label;
        button.classList.remove("dfe-c-fe-button-menu__item--copied");
        button.removeAttribute("aria-live");
    };

    const closeAllMenus = (exceptToggle = null) => {
        document.querySelectorAll("[data-button-menu-toggle]").forEach((toggle) => {
            if (toggle === exceptToggle) {
                return;
            }

            const menuId = toggle.getAttribute("aria-controls");
            const menu = menuId ? document.getElementById(menuId) : null;
            toggle.setAttribute("aria-expanded", "false");
            if (menu) {
                menu.hidden = true;
                resetMenuPosition(menu);
                menu.querySelectorAll("[data-copy-text]").forEach((button) => {
                    if (button instanceof HTMLElement) {
                        resetCopyButton(button);
                    }
                });
            }
        });
    };

    const positionMenu = (toggle, menu) => {
        menu.hidden = false;
        resetMenuPosition(menu);

        const toggleRect = toggle.getBoundingClientRect();
        const menuWidth = Math.max(toggleRect.width, 248);
        menu.style.minWidth = `${menuWidth}px`;

        const menuRect = menu.getBoundingClientRect();
        const gap = 4;
        let top = toggleRect.bottom + gap;
        let left = toggleRect.right - menuWidth;

        if (left < 8) {
            left = 8;
        }

        if (left + menuWidth > window.innerWidth - 8) {
            left = Math.max(8, window.innerWidth - menuWidth - 8);
        }

        if (top + menuRect.height > window.innerHeight - 8) {
            top = Math.max(8, toggleRect.top - menuRect.height - gap);
        }

        menu.style.top = `${top}px`;
        menu.style.left = `${left}px`;
        menu.style.right = "auto";
    };

    const toCloneUrl = (url) => {
        const trimmed = String(url || "").trim().replace(/\/+$/, "");
        if (!trimmed) {
            return "";
        }

        return /\.git$/i.test(trimmed) ? trimmed : `${trimmed}.git`;
    };

    const copyText = async (text) => {
        if (navigator.clipboard?.writeText) {
            await navigator.clipboard.writeText(text);
            return;
        }

        const input = document.createElement("textarea");
        input.value = text;
        input.setAttribute("readonly", "");
        input.style.position = "absolute";
        input.style.left = "-9999px";
        document.body.appendChild(input);
        input.select();
        document.execCommand("copy");
        document.body.removeChild(input);
    };

    const updateView = () => {
        const query = normalise(searchInput.value);
        let visibleCount = 0;

        getRows().forEach((row) => {
            const status = (row.getAttribute("data-status") || "").toLowerCase();
            const searchText = (row.getAttribute("data-search") || "").toLowerCase();
            const matchesFilter = activeFilter === "all" || status === activeFilter;
            const matchesSearch = matchesQuery(searchText, query);
            const visible = matchesFilter && matchesSearch;

            row.hidden = !visible;
            row.classList.toggle("is-filtered-out", !visible);

            if (visible) {
                visibleCount += 1;
            }
        });

        if (countElement) {
            const label = visibleCount === 1 ? "prototype" : "prototypes";
            countElement.textContent = `Showing ${visibleCount} ${label}`;
        }

        if (emptyResults) {
            emptyResults.hidden = visibleCount > 0;
        }

        appList.hidden = visibleCount === 0 && getRows().length > 0;
    };

    const setCount = (selector, value) => {
        const element = document.querySelector(selector);
        if (element) {
            element.textContent = String(value);
        }
    };

    const updateCounts = (data) => {
        const total = data.prototypes?.length ?? 0;

        setCount('[data-filter-count="all"]', total);
        setCount('[data-filter-count="live"]', data.liveCount ?? 0);
        setCount('[data-filter-count="active"]', data.activeJobCount ?? 0);
        setCount('[data-filter-count="failed"]', data.failedCount ?? 0);
        setCount('[data-filter-count="archived"]', data.archivedCount ?? 0);

        document.querySelectorAll(".app-side-nav__item .app-side-nav__count").forEach((countEl) => {
            const link = countEl.closest("a");
            if (!link) {
                return;
            }

            const href = link.getAttribute("href") || "";
            if (href.includes("scope=mine") || (!href.includes("scope=") && !href.includes("team="))) {
                // Keep "Your prototypes" in sync when possible.
                if (typeof data.yourPrototypeCount === "number" && href.includes("scope=mine")) {
                    countEl.textContent = String(data.yourPrototypeCount);
                }
            }

            if (href.includes("scope=all") && typeof data.allPrototypeCount === "number") {
                countEl.textContent = String(data.allPrototypeCount);
            }

            if (href.includes("team=") && Array.isArray(data.teams)) {
                const teamId = new URL(href, window.location.origin).searchParams.get("team");
                const team = data.teams.find((item) => String(item.id).toLowerCase() === String(teamId).toLowerCase());
                if (team) {
                    countEl.textContent = String(team.count);
                }
            }
        });

        const yourLink = document.querySelector('.app-side-nav__link[href*="scope=mine"] .app-side-nav__count');
        if (yourLink && typeof data.yourPrototypeCount === "number") {
            yourLink.textContent = String(data.yourPrototypeCount);
        }
    };

    const renderOpenControl = (prototype) => {
        if (prototype.hasOpenUrl && prototype.openUrl) {
            return `<a class="govuk-button dfe-c-fe-app-row__action"
                       href="${escapeHtml(prototype.openUrl)}"
                       target="_blank"
                       rel="noopener noreferrer">
                        Open<span class="govuk-visually-hidden"> ${escapeHtml(prototype.name)}</span>
                    </a>`;
        }

        return `<button type="button"
                        class="govuk-button dfe-c-fe-app-row__action"
                        disabled
                        aria-disabled="true">
                    Open<span class="govuk-visually-hidden"> ${escapeHtml(prototype.name)} (not available yet)</span>
                </button>`;
    };

    const renderGitHubControl = (prototype) => {
        const repositoryUrl = prototype.repositoryUrl || "";
        const cloneUrl = toCloneUrl(prototype.cloneUrl || prototype.repositoryUrl);
        if (!repositoryUrl || !cloneUrl) {
            return `<button type="button"
                            class="govuk-button govuk-button--secondary dfe-c-fe-app-row__action"
                            disabled
                            aria-disabled="true">
                        GitHub<span class="govuk-visually-hidden"> for ${escapeHtml(prototype.name)} (not available)</span>
                    </button>`;
        }

        const menuId = `prototype-github-menu-${String(prototype.id).replaceAll("-", "")}`;
        return `<div class="dfe-c-fe-button-menu">
                    <button type="button"
                            class="govuk-button govuk-button--secondary dfe-c-fe-app-row__action dfe-c-fe-button-menu__toggle"
                            aria-expanded="false"
                            aria-haspopup="true"
                            aria-controls="${escapeHtml(menuId)}"
                            data-button-menu-toggle>
                        GitHub<span class="govuk-visually-hidden"> for ${escapeHtml(prototype.name)}</span>
                    </button>
                    <ul class="dfe-c-fe-button-menu__list"
                        id="${escapeHtml(menuId)}"
                        role="menu"
                        hidden>
                        <li role="none">
                            <a class="dfe-c-fe-button-menu__item"
                               role="menuitem"
                               href="${escapeHtml(repositoryUrl)}"
                               target="_blank"
                               rel="noopener noreferrer">
                                Open on GitHub
                            </a>
                        </li>
                        <li role="none">
                            <button type="button"
                                    class="dfe-c-fe-button-menu__item"
                                    role="menuitem"
                                    data-copy-text="${escapeHtml(cloneUrl)}"
                                    data-copy-label="Copy repo URL (clone)">
                                Copy repo URL (clone)
                            </button>
                        </li>
                    </ul>
                </div>`;
    };

    const renderRow = (prototype) => {
        const initial = (prototype.name || "?").trim().charAt(0).toUpperCase() || "?";
        return `<li class="dfe-c-fe-app-row dfe-c-fe-app-row--list"
                    data-prototype-id="${escapeHtml(prototype.id)}"
                    data-status="${escapeHtml(prototype.statusFilter)}"
                    data-search="${escapeHtml(prototype.searchText)}">
            <div class="dfe-c-fe-app-row__name-col">
                <span class="dfe-c-fe-app-row__icon" aria-hidden="true">${escapeHtml(initial)}</span>
                <span class="dfe-c-fe-app-row__content">
                    <span class="dfe-c-fe-app-row__name">${escapeHtml(prototype.name)}</span>
                    <span class="dfe-c-fe-app-row__meta">
                        ${escapeHtml(prototype.businessArea)}
                    </span>
                </span>
            </div>
            <div class="dfe-c-fe-app-row__status">
                <span class="${escapeHtml(prototype.badgeClass)}">${escapeHtml(prototype.badgeLabel)}</span>
            </div>
            <div class="dfe-c-fe-app-row__manage">
                <a class="govuk-button govuk-button--secondary dfe-c-fe-app-row__action"
                   href="${escapeHtml(prototype.manageUrl)}">
                    Manage<span class="govuk-visually-hidden"> ${escapeHtml(prototype.name)}</span>
                </a>
            </div>
            <div class="dfe-c-fe-app-row__github">
                ${renderGitHubControl(prototype)}
            </div>
            <div class="dfe-c-fe-app-row__open-col">
                ${renderOpenControl(prototype)}
            </div>
        </li>`;
    };

    const buildSignature = (data) =>
        JSON.stringify((data.prototypes || []).map((item) => [
            item.id,
            item.status,
            item.hasOpenUrl,
            item.repositoryUrl || "",
            item.cloneUrl || ""
        ]));

    const stopPolling = () => {
        if (pollTimer) {
            window.clearInterval(pollTimer);
            pollTimer = null;
        }
    };

    const startPolling = () => {
        if (pollTimer || !snapshotUrl) {
            return;
        }

        pollTimer = window.setInterval(refreshSnapshot, pollIntervalMs);
    };

    const refreshSnapshot = async () => {
        if (!snapshotUrl) {
            return;
        }

        try {
            const response = await fetch(snapshotUrl, {
                headers: { Accept: "application/json" }
            });

            if (!response.ok) {
                return;
            }

            const data = await response.json();
            const signature = buildSignature(data);

            if (signature !== lastSignature) {
                const hadRows = getRows().length > 0;
                const nextCount = data.prototypes?.length ?? 0;

                if (hadRows && nextCount === 0) {
                    window.location.reload();
                    return;
                }

                lastSignature = signature;
                closeAllMenus();
                appList.innerHTML = (data.prototypes || []).map(renderRow).join("");
                updateCounts(data);
                updateView();
            } else {
                updateCounts(data);
            }

            if (data.hasActiveJobs) {
                startPolling();
            } else {
                stopPolling();
            }
        } catch {
            // Keep polling through transient errors while jobs are active.
        }
    };

    searchInput.addEventListener("input", updateView);
    searchInput.addEventListener("search", updateView);

    statusFilters.forEach((button) => {
        button.addEventListener("click", (event) => {
            event.preventDefault();
            setActiveFilter(getFilterValue(button));
            updateView();
        });
    });

    clearFiltersButton?.addEventListener("click", () => {
        searchInput.value = "";
        setActiveFilter("all");
        updateView();
        searchInput.focus();
    });

    document.addEventListener("click", (event) => {
        const target = event.target;
        if (!(target instanceof Element)) {
            return;
        }

        const toggle = target.closest("[data-button-menu-toggle]");
        if (toggle instanceof HTMLButtonElement && appList.contains(toggle)) {
            event.preventDefault();
            const menuId = toggle.getAttribute("aria-controls");
            const menu = menuId ? document.getElementById(menuId) : null;
            const willOpen = toggle.getAttribute("aria-expanded") !== "true";
            closeAllMenus(willOpen ? toggle : null);
            toggle.setAttribute("aria-expanded", willOpen ? "true" : "false");
            if (menu) {
                if (willOpen) {
                    positionMenu(toggle, menu);
                } else {
                    menu.hidden = true;
                    resetMenuPosition(menu);
                }
            }
            return;
        }

        const copyButton = target.closest("[data-copy-text]");
        if (copyButton instanceof HTMLElement && appList.contains(copyButton)) {
            event.preventDefault();
            event.stopPropagation();
            const text = toCloneUrl(copyButton.getAttribute("data-copy-text") ?? "");
            if (!text) {
                return;
            }

            const originalLabel = copyButton.getAttribute("data-copy-label")
                || copyButton.textContent?.trim()
                || "Copy repo URL (clone)";
            copyButton.setAttribute("data-copy-label", originalLabel);

            copyText(text)
                .then(() => {
                    copyButton.textContent = "Copied to clipboard";
                    copyButton.classList.add("dfe-c-fe-button-menu__item--copied");
                    copyButton.setAttribute("aria-live", "polite");
                    window.setTimeout(() => {
                        resetCopyButton(copyButton);
                        closeAllMenus();
                    }, 1600);
                })
                .catch(() => {
                    copyButton.textContent = "Copy failed";
                    copyButton.classList.remove("dfe-c-fe-button-menu__item--copied");
                    window.setTimeout(() => {
                        resetCopyButton(copyButton);
                    }, 1600);
                });
            return;
        }

        if (!target.closest(".dfe-c-fe-button-menu")) {
            closeAllMenus();
        }
    });

    window.addEventListener("resize", () => closeAllMenus());
    window.addEventListener("scroll", () => closeAllMenus(), true);

    document.addEventListener("keydown", (event) => {
        if (event.key === "Escape") {
            closeAllMenus();
        }
    });

    updateView();

    lastSignature = buildSignature({
        prototypes: getRows().map((row) => ({
            id: row.dataset.prototypeId,
            status: row.dataset.status,
            hasOpenUrl: Boolean(row.querySelector(".dfe-c-fe-app-row__open-col a.dfe-c-fe-app-row__action")),
            repositoryUrl: row.querySelector(".dfe-c-fe-app-row__github a.dfe-c-fe-button-menu__item")?.getAttribute("href") || "",
            cloneUrl: row.querySelector(".dfe-c-fe-app-row__github [data-copy-text]")?.getAttribute("data-copy-text") || ""
        }))
    });

    if (appList.dataset.hasActiveJobs === "true") {
        startPolling();
        refreshSnapshot();
    }
})();
