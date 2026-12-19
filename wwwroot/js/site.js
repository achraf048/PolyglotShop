document.addEventListener('DOMContentLoaded', () => {
    // 1. Dark / Light Theme Switcher (persisted to localStorage)
    const themeToggle = document.getElementById('themeToggle');
    if (themeToggle) {
        themeToggle.addEventListener('click', () => {
            const current = document.documentElement.getAttribute('data-theme') || 'dark';
            const next = current === 'dark' ? 'light' : 'dark';
            document.documentElement.setAttribute('data-theme', next);
            try {
                localStorage.setItem('polyglotshop-theme', next);
            } catch {
                // Ignore storage quota / privacy mode errors
            }
            themeToggle.setAttribute('aria-label', next === 'dark' ? 'Switch to light mode' : 'Switch to dark mode');
        });
    }

    // 2. Auto-dismiss transient success & info banners
    document.querySelectorAll('.t-alert-success, .t-alert-info').forEach((el) => {
        setTimeout(() => {
            const instance = bootstrap.Alert.getOrCreateInstance(el);
            instance.close();
        }, 6000);
    });

    // 3. Neutral fallback when a product image fails to load (including offline or already-failed)
    const applyProductImageFallback = (img) => {
        const wrapper = img.parentElement;
        if (!wrapper || wrapper.dataset.fallbackApplied === 'true') return;

        const title = (img.getAttribute('alt') || 'Product').trim();
        const initials = title
            .split(/\s+/)
            .slice(0, 2)
            .map((w) => w.charAt(0).toUpperCase())
            .join('') || 'PS';

        if (img.id === 'productImagePreview') {
            img.classList.add('d-none');
            let fallbackEl = wrapper.querySelector('.t-media-fallback');
            if (!fallbackEl) {
                fallbackEl = document.createElement('div');
                fallbackEl.className = 't-media-fallback';
                fallbackEl.setAttribute('aria-label', title);
                fallbackEl.innerHTML = `<span class="t-media-fallback-icon">${initials}</span><span class="small">Image unavailable</span>`;
                wrapper.appendChild(fallbackEl);
            } else {
                fallbackEl.classList.remove('d-none');
            }
            return;
        }

        wrapper.dataset.fallbackApplied = 'true';
        const isCompact = wrapper.classList.contains('t-media-thumb') || wrapper.classList.contains('t-media-mini');
        const iconStyle = wrapper.classList.contains('t-media-mini')
            ? ' style="width: 24px; height: 24px; font-size: 0.65rem;"'
            : wrapper.classList.contains('t-media-thumb')
                ? ' style="width: 34px; height: 34px; font-size: 0.8rem;"'
                : '';

        wrapper.innerHTML = isCompact
            ? `<div class="t-media-fallback" aria-label="${title}"><span class="t-media-fallback-icon"${iconStyle}>${initials}</span></div>`
            : `<div class="t-media-fallback" aria-label="${title}"><span class="t-media-fallback-icon">${initials}</span><span class="small">Image unavailable</span></div>`;
    };

    document.querySelectorAll('img[data-fallback="product"]').forEach((img) => {
        img.addEventListener('error', () => applyProductImageFallback(img));
        if (img.complete && img.naturalWidth === 0) {
            applyProductImageFallback(img);
        }
    });

    // 4. Rounded - / + quantity steppers
    document.querySelectorAll('[data-stepper]').forEach((stepper) => {
        const input = stepper.querySelector('input[type="number"]');
        if (!input) return;

        stepper.querySelectorAll('[data-step]').forEach((btn) => {
            btn.addEventListener('click', () => {
                const delta = parseInt(btn.getAttribute('data-step') || '0', 10);
                const min = parseInt(input.getAttribute('min') || '1', 10);
                const max = parseInt(input.getAttribute('max') || '999', 10);
                const current = parseInt(input.value || String(min), 10);
                const next = Math.min(max, Math.max(min, current + delta));
                input.value = String(next);
            });
        });
    });

    // 5. One-click demo account credentials on Login page
    document.querySelectorAll('[data-demo-email]').forEach((btn) => {
        btn.addEventListener('click', () => {
            const emailInput = document.getElementById('Email');
            const passInput = document.getElementById('Password');
            if (emailInput && passInput) {
                emailInput.value = btn.getAttribute('data-demo-email') || '';
                passInput.value = btn.getAttribute('data-demo-password') || '';
                emailInput.focus();
            }
        });
    });

    // 6. Live image preview on Admin Product Form
    const imageUrlInput = document.getElementById('ImageUrl');
    const previewImg = document.getElementById('productImagePreview');
    if (imageUrlInput && previewImg) {
        imageUrlInput.addEventListener('input', () => {
            const val = imageUrlInput.value.trim();
            const fallbackEl = previewImg.parentElement?.querySelector('.t-media-fallback');
            if (val) {
                previewImg.classList.remove('d-none');
                if (fallbackEl) fallbackEl.classList.add('d-none');
                previewImg.src = val;
            } else {
                previewImg.classList.add('d-none');
                if (fallbackEl) fallbackEl.classList.remove('d-none');
            }
        });
    }

    // 7. Styled Theme-Aware Confirmation Modal for Critical Actions
    const modalEl = document.getElementById('confirmActionModal');
    if (modalEl && typeof bootstrap !== 'undefined') {
        const modalInstance = new bootstrap.Modal(modalEl);
        const titleEl = document.getElementById('confirmModalTitle');
        const msgEl = document.getElementById('confirmModalMessage');
        const badgeEl = document.getElementById('confirmModalBadge');
        const submitBtn = document.getElementById('confirmModalSubmit');
        let pendingForm = null;

        const openConfirm = (form, title, message, btnText, variant) => {
            pendingForm = form;
            titleEl.textContent = title || 'Confirm Action';
            msgEl.textContent = message || 'Are you sure you want to proceed?';
            submitBtn.textContent = btnText || 'Confirm';

            if (variant === 'danger') {
                badgeEl.className = 't-pill t-pill-rose';
                badgeEl.textContent = 'Confirm';
                submitBtn.className = 'btn btn-danger-soft btn-sm';
            } else if (variant === 'graph') {
                badgeEl.className = 't-pill t-pill-graph-soft';
                badgeEl.textContent = 'Checkout';
                submitBtn.className = 'btn btn-brand btn-sm';
            } else {
                badgeEl.className = 't-pill t-pill-amber';
                badgeEl.textContent = 'Confirm';
                submitBtn.className = 'btn btn-brand btn-sm';
            }

            modalInstance.show();
        };

        submitBtn.addEventListener('click', () => {
            if (!pendingForm) return;
            const formToSubmit = pendingForm;
            pendingForm = null;
            formToSubmit.dataset.confirmed = 'true';
            modalInstance.hide();
            formToSubmit.submit();
        });

        modalEl.addEventListener('hidden.bs.modal', () => {
            pendingForm = null;
        });

        document.querySelectorAll('form[data-confirm-message]').forEach((form) => {
            form.addEventListener('submit', (e) => {
                if (form.dataset.confirmed === 'true') {
                    return;
                }

                // Conditional confirmation when a specific field value is chosen (e.g., status = Cancelled)
                const watchSelector = form.getAttribute('data-confirm-watch');
                const triggerValue = form.getAttribute('data-confirm-on-value');
                if (watchSelector && triggerValue) {
                    const field = form.querySelector(watchSelector);
                    if (!field || field.value !== triggerValue) {
                        return;
                    }
                }

                e.preventDefault();
                openConfirm(
                    form,
                    form.getAttribute('data-confirm-title'),
                    form.getAttribute('data-confirm-message'),
                    form.getAttribute('data-confirm-btn'),
                    form.getAttribute('data-confirm-variant')
                );
            });
        });
    }
});
