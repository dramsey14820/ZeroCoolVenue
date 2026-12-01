(() => {
  const MOBILE_BREAKPOINT = 767;
  const PARALLAX_RANGE_PX = 18;

  let parallaxTicking = false;
  let windowBound = false;

  function isMotionDisabled() {
    const shell = document.querySelector('.venue-shell');
    if (shell && shell.classList.contains('no-animations')) {
      return true;
    }
    if (window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
      return true;
    }
    return false;
  }

  function isMobileViewport() {
    return window.innerWidth <= MOBILE_BREAKPOINT;
  }

  function initScrollReveals() {
    const items = Array.from(document.querySelectorAll('[data-reveal]'));
    if (items.length === 0) {
      return;
    }

    if (isMotionDisabled() || isMobileViewport() || typeof IntersectionObserver === 'undefined') {
      items.forEach((el) => {
        el.classList.add('is-revealed');
      });
      return;
    }

    const observer = new IntersectionObserver(
      (entries) => {
        entries.forEach((entry) => {
          if (!entry.isIntersecting) {
            return;
          }
          const target = entry.target;
          const delay = Number(target.getAttribute('data-reveal-delay') || '0');
          if (delay > 0) {
            target.style.transitionDelay = `${Math.min(delay, 450)}ms`;
          }
          target.classList.add('is-revealed');
          observer.unobserve(target);
        });
      },
      { threshold: 0.12, rootMargin: '0px 0px -40px 0px' }
    );

    items.forEach((el) => {
      if (!el.classList.contains('is-revealed')) {
        observer.observe(el);
      }
    });
  }

  function updateGalleryParallax() {
    parallaxTicking = false;
    const cards = document.querySelectorAll('[data-parallax-card]');
    if (cards.length === 0) {
      return;
    }

    if (isMotionDisabled() || isMobileViewport()) {
      cards.forEach((card) => card.style.setProperty('--parallax-y', '0px'));
      return;
    }

    const vh = window.innerHeight || 1;
    cards.forEach((card) => {
      const rect = card.getBoundingClientRect();
      const center = rect.top + rect.height / 2;
      const normalized = Math.max(-1, Math.min(1, (center - vh / 2) / (vh / 2)));
      const offset = (-normalized * PARALLAX_RANGE_PX).toFixed(2);
      card.style.setProperty('--parallax-y', `${offset}px`);
    });
  }

  function onParallaxScroll() {
    if (!parallaxTicking) {
      parallaxTicking = true;
      window.requestAnimationFrame(updateGalleryParallax);
    }
  }

  function initVenueFilm() {
    const section = document.querySelector('section.home-film');
    if (!section) {
      return;
    }

    const video = section.querySelector('video[data-autoplay-video]');
    if (!video || video.dataset.filmBound === 'true') {
      return;
    }
    video.dataset.filmBound = 'true';

    const muteBtn = section.querySelector('[data-video-mute-toggle]');
    const playBtn = section.querySelector('[data-video-play-toggle]');
    const langButtons = Array.from(section.querySelectorAll('[data-video-lang]'));

    const syncButtons = () => {
      if (muteBtn) {
        muteBtn.setAttribute('aria-pressed', video.muted ? 'true' : 'false');
        muteBtn.textContent = video.muted ? 'Sound Off' : 'Sound On';
      }
      if (playBtn) {
        const paused = video.paused;
        playBtn.setAttribute('aria-pressed', paused ? 'false' : 'true');
        playBtn.textContent = paused ? 'Play Film' : 'Pause Film';
      }
    };

    if (muteBtn) {
      muteBtn.addEventListener('click', () => {
        video.muted = !video.muted;
        if (!video.muted && video.paused) {
          video.play().catch(() => {});
        }
        syncButtons();
      });
    }

    if (playBtn) {
      playBtn.addEventListener('click', () => {
        if (video.paused) {
          video.play().catch(() => {});
        } else {
          video.pause();
        }
        syncButtons();
      });
    }

    langButtons.forEach((btn) => {
      btn.addEventListener('click', () => {
        const src = btn.getAttribute('data-video-src');
        if (!src) {
          return;
        }
        const source = video.querySelector('source');
        const wasPlaying = !video.paused;
        if (source) {
          source.setAttribute('src', src);
        } else {
          video.setAttribute('src', src);
        }
        video.load();
        if (wasPlaying) {
          video.play().catch(() => {});
        }
        langButtons.forEach((b) => b.classList.toggle('is-active', b === btn));
        syncButtons();
      });
    });

    video.addEventListener('play', syncButtons);
    video.addEventListener('pause', syncButtons);
    syncButtons();

    if (!isMotionDisabled() && typeof IntersectionObserver !== 'undefined') {
      const videoObserver = new IntersectionObserver(
        (entries) => {
          entries.forEach((entry) => {
            if (entry.isIntersecting) {
              video.muted = true;
              video.play().catch(() => {});
            } else if (!video.paused) {
              video.pause();
            }
          });
        },
        { threshold: 0.35 }
      );
      videoObserver.observe(video);
    }
  }

  function bindWindowListeners() {
    if (windowBound) {
      return;
    }
    windowBound = true;
    window.addEventListener('scroll', onParallaxScroll, { passive: true });
    window.addEventListener('resize', updateGalleryParallax, { passive: true });
  }

  function initHomeEffects() {
    bindWindowListeners();
    initScrollReveals();
    updateGalleryParallax();
    initVenueFilm();
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', initHomeEffects, { once: true });
  } else {
    initHomeEffects();
  }

  if (window.Blazor && typeof window.Blazor.addEventListener === 'function') {
    window.Blazor.addEventListener('enhancedload', initHomeEffects);
  } else {
    window.addEventListener('load', () => {
      if (window.Blazor && typeof window.Blazor.addEventListener === 'function') {
        window.Blazor.addEventListener('enhancedload', initHomeEffects);
      }
    }, { once: true });
  }
})();
