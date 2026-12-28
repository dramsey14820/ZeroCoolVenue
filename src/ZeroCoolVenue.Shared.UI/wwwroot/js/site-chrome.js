(() => {
  const SCROLL_THRESHOLD = 36;
  const HIDE_THRESHOLD = 160;

  let lastScrollY = 0;
  let scrollTicking = false;
  let initializedWindowListeners = false;

  function prefersReducedMotion() {
    const shell = document.querySelector('.venue-shell');
    if (shell && shell.classList.contains('no-animations')) {
      return true;
    }
    return window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
  }

  function updateHeaderState() {
    scrollTicking = false;
    const shell = document.querySelector('.venue-shell');
    const header = document.querySelector('.site-header');
    if (!header || !shell) {
      return;
    }

    const isHome = shell.classList.contains('is-home');
    const currentY = Math.max(window.scrollY || window.pageYOffset || 0, 0);
    const drawer = document.getElementById('site-mobile-drawer');
    const drawerOpen = drawer ? drawer.classList.contains('is-open') : false;
    const utility = document.querySelector('details.site-utility');
    const utilityOpen = utility ? utility.hasAttribute('open') : false;
    const langSwitcher = document.querySelector('details.site-lang-switcher');
    const langOpen = langSwitcher ? langSwitcher.hasAttribute('open') : false;

    if (currentY > SCROLL_THRESHOLD) {
      header.classList.add('is-scrolled');
    } else {
      header.classList.remove('is-scrolled');
    }

    if (drawerOpen || utilityOpen || langOpen || prefersReducedMotion() || currentY <= HIDE_THRESHOLD) {
      header.classList.remove('is-hidden');
    } else if (currentY > lastScrollY + 4) {
      header.classList.add('is-hidden');
    } else if (currentY < lastScrollY - 4) {
      header.classList.remove('is-hidden');
    }

    lastScrollY = currentY;
  }

  function onScroll() {
    if (!scrollTicking) {
      scrollTicking = true;
      window.requestAnimationFrame(updateHeaderState);
    }
  }

  function positionNavIndicator(nav, indicator, target) {
    if (!nav || !indicator) {
      return;
    }

    if (!target) {
      indicator.style.opacity = '0';
      indicator.style.width = '0px';
      return;
    }

    const navRect = nav.getBoundingClientRect();
    const linkRect = target.getBoundingClientRect();
    if (linkRect.width <= 0) {
      indicator.style.opacity = '0';
      return;
    }

    const left = linkRect.left - navRect.left;
    indicator.style.transform = `translateX(${left}px)`;
    indicator.style.width = `${linkRect.width}px`;
    indicator.style.opacity = '1';
  }

  function bindNavIndicator() {
    const nav = document.querySelector('nav.site-nav');
    if (!nav) {
      return;
    }

    const indicator = nav.querySelector('.site-nav__indicator');
    if (!indicator) {
      return;
    }

    const getActiveLink = () => nav.querySelector('a.is-active, a[aria-current="page"]');
    positionNavIndicator(nav, indicator, getActiveLink());
  }

  function setDrawerOpen(isOpen) {
    const drawer = document.getElementById('site-mobile-drawer');
    const backdrop = document.querySelector('.mobile-drawer-backdrop');
    const toggle = document.querySelector('.site-menu-toggle');
    const header = document.querySelector('.site-header');

    if (!drawer) {
      return;
    }

    drawer.classList.toggle('is-open', isOpen);
    drawer.setAttribute('aria-hidden', isOpen ? 'false' : 'true');
    drawer.inert = !isOpen;

    if (backdrop) {
      backdrop.classList.toggle('is-open', isOpen);
      if (isOpen) {
        backdrop.removeAttribute('hidden');
      } else {
        backdrop.setAttribute('hidden', '');
      }
    }

    if (toggle) {
      toggle.setAttribute('aria-expanded', isOpen ? 'true' : 'false');
    }

    if (isOpen && header) {
      header.classList.remove('is-hidden');
    }

    document.body.style.overflow = isOpen ? 'hidden' : '';
  }

  function bindMobileDrawer() {
    const toggle = document.querySelector('.site-menu-toggle');
    const drawer = document.getElementById('site-mobile-drawer');
    const backdrop = document.querySelector('.mobile-drawer-backdrop');

    if (!toggle || !drawer) {
      return;
    }

    setDrawerOpen(false);

    if (toggle.dataset.drawerBound !== 'true') {
      toggle.dataset.drawerBound = 'true';
      toggle.addEventListener('click', () => {
        const isOpen = drawer.classList.contains('is-open');
        setDrawerOpen(!isOpen);
      });
    }

    if (backdrop && backdrop.dataset.drawerBound !== 'true') {
      backdrop.dataset.drawerBound = 'true';
      backdrop.addEventListener('click', () => setDrawerOpen(false));
    }

    drawer.querySelectorAll('[data-drawer-close], a').forEach((el) => {
      if (el.dataset.drawerCloseBound !== 'true') {
        el.dataset.drawerCloseBound = 'true';
        el.addEventListener('click', () => setDrawerOpen(false));
      }
    });
  }

  function closeUtilityMenu() {
    document.querySelectorAll('details.site-utility[open]').forEach((details) => {
      details.removeAttribute('open');
    });
  }

  function closeLangSwitcher() {
    document.querySelectorAll('details.site-lang-switcher[open]').forEach((details) => {
      details.removeAttribute('open');
    });
  }

  function bindWindowListeners() {
    if (initializedWindowListeners) {
      return;
    }
    initializedWindowListeners = true;

    window.addEventListener('scroll', onScroll, { passive: true });
    window.addEventListener('resize', () => {
      const nav = document.querySelector('nav.site-nav');
      const indicator = nav ? nav.querySelector('.site-nav__indicator') : null;
      const active = nav ? nav.querySelector('a.is-active, a[aria-current="page"]') : null;
      positionNavIndicator(nav, indicator, active);
      if (window.innerWidth > 1080) {
        setDrawerOpen(false);
      }
    }, { passive: true });

    document.addEventListener('click', (event) => {
      const target = event.target;
      if (!(target instanceof Element)) {
        return;
      }
      if (!target.closest('details.site-utility')) {
        closeUtilityMenu();
      }
      if (!target.closest('details.site-lang-switcher')) {
        closeLangSwitcher();
      }
    });

    document.addEventListener('keydown', (event) => {
      if (event.key === 'Escape') {
        setDrawerOpen(false);
        closeUtilityMenu();
        closeLangSwitcher();
      }
    });
  }

  function initSiteChrome() {
    lastScrollY = Math.max(window.scrollY || window.pageYOffset || 0, 0);
    bindWindowListeners();
    bindMobileDrawer();
    bindNavIndicator();
    updateHeaderState();
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', initSiteChrome, { once: true });
  } else {
    initSiteChrome();
  }

  if (window.Blazor && typeof window.Blazor.addEventListener === 'function') {
    window.Blazor.addEventListener('enhancedload', initSiteChrome);
  } else {
    window.addEventListener('load', () => {
      if (window.Blazor && typeof window.Blazor.addEventListener === 'function') {
        window.Blazor.addEventListener('enhancedload', initSiteChrome);
      }
    }, { once: true });
  }
  const HEX_PATTERN = /^#[0-9a-fA-F]{6}$/;

  function setTextValueAndNotify(textInput, value) {
    textInput.value = value;
    textInput.dispatchEvent(new Event('input', { bubbles: true }));
    textInput.dispatchEvent(new Event('change', { bubbles: true }));
  }

  // Delegated, render-mode independent (static SSR + interactive) color swatch <-> hex text pairing.
  document.addEventListener('input', (event) => {
    const target = event.target;
    if (!(target instanceof HTMLInputElement)) {
      return;
    }

    if (target.type === 'color' && target.dataset.colorPair) {
      const textInput = document.getElementById(target.dataset.colorPair);
      if (textInput) {
        setTextValueAndNotify(textInput, target.value);
      }
      return;
    }

    if (target.type === 'text' && target.id) {
      const value = target.value.trim();
      if (HEX_PATTERN.test(value)) {
        const picker = document.querySelector(`input[type="color"][data-color-pair="${CSS.escape(target.id)}"]`);
        if (picker) {
          picker.value = value.toLowerCase();
        }
      }
    }
  });

  document.addEventListener('click', (event) => {
    const button = event.target instanceof Element ? event.target.closest('[data-color-clear]') : null;
    if (!button) {
      return;
    }

    const textInput = document.getElementById(button.getAttribute('data-color-clear'));
    if (textInput) {
      setTextValueAndNotify(textInput, '');
      const picker = document.querySelector(`input[type="color"][data-color-pair="${CSS.escape(textInput.id)}"]`);
      if (picker && picker.dataset.colorFallback) {
        picker.value = picker.dataset.colorFallback;
      }
    }
  });

  window.zeroCoolScrollToElement = (elementId) => {
    if (!elementId) {
      return;
    }

    const target = document.getElementById(elementId);
    if (!target || typeof target.scrollIntoView !== 'function') {
      return;
    }

    target.scrollIntoView({
      behavior: prefersReducedMotion() ? 'auto' : 'smooth',
      block: 'start'
    });
  };
})();
