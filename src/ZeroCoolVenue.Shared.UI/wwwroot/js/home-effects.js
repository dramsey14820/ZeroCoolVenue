(() => {
  const MOBILE_BREAKPOINT = 767;
  const PARALLAX_RANGE_PX = 18;

  let parallaxTicking = false;
  let windowBound = false;
  let activeFilmObserver = null;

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
      if (activeFilmObserver) {
        activeFilmObserver.disconnect();
        activeFilmObserver = null;
      }
      return;
    }

    const video = section.querySelector('video[data-autoplay-video]');
    if (!video || video.dataset.filmBound === 'true') {
      return;
    }
    video.dataset.filmBound = 'true';

    if (activeFilmObserver) {
      activeFilmObserver.disconnect();
      activeFilmObserver = null;
    }

    const mediaContainer = section.querySelector('.home-film__media') || video;
    const muteBtn = section.querySelector('[data-video-mute-toggle]');
    const playBtn = section.querySelector('[data-video-play-toggle]');
    const langButtons = Array.from(section.querySelectorAll('[data-video-lang]'));

    // Ensure muted IDL properties are synced after Blazor enhanced navigation DOM morphing.
    video.defaultMuted = true;
    video.muted = true;

    let userPaused = false;
    let wasPlayingBeforeExit = false;

    const isActivelyPlaying = () =>
      !video.paused && !video.ended && video.readyState >= 2;

    const getConfiguredSrc = () => {
      const source = video.querySelector('source');
      return (source && source.getAttribute('src')) || video.getAttribute('src') || '';
    };

    const ensureMediaReady = () => {
      const configuredSrc = getConfiguredSrc();
      if (configuredSrc && video.getAttribute('src') !== configuredSrc) {
        video.setAttribute('src', configuredSrc);
      }

      const noSource = typeof HTMLMediaElement !== 'undefined'
        && video.networkState === HTMLMediaElement.NETWORK_NO_SOURCE;
      if (!video.currentSrc || video.readyState === 0 || noSource) {
        video.load();
      }
    };

    const syncButtons = () => {
      if (muteBtn) {
        muteBtn.setAttribute('aria-pressed', video.muted ? 'true' : 'false');
        muteBtn.setAttribute('aria-label', video.muted ? 'Sound off — turn commercial sound on' : 'Sound on — turn commercial sound off');
        const muteLabel = muteBtn.querySelector('[data-video-mute-label]');
        const labelText = video.muted ? '🔇 Sound off' : '🔊 Sound on';
        if (muteLabel) {
          muteLabel.textContent = labelText;
        } else {
          muteBtn.textContent = labelText;
        }
      }
      if (playBtn) {
        const playing = isActivelyPlaying();
        playBtn.hidden = playing;
        playBtn.setAttribute('aria-pressed', playing ? 'true' : 'false');
      }
    };

    const startPlayback = ({ allowMutedFallback = true } = {}) => {
      userPaused = false;
      ensureMediaReady();

      const playPromise = video.play();
      if (playPromise && typeof playPromise.then === 'function') {
        playPromise
          .then(() => {
            syncButtons();
          })
          .catch(() => {
            if (allowMutedFallback && !video.muted) {
              video.muted = true;
              const retryPromise = video.play();
              if (retryPromise && typeof retryPromise.then === 'function') {
                retryPromise
                  .then(() => {
                    syncButtons();
                  })
                  .catch(() => {
                    video.pause();
                    syncButtons();
                  });
              } else {
                syncButtons();
              }
              return;
            }
            video.pause();
            syncButtons();
          });
      } else {
        syncButtons();
      }
    };

    const attemptAutoplay = () => {
      if (userPaused || isMotionDisabled()) {
        syncButtons();
        return;
      }
      video.muted = true;
      startPlayback({ allowMutedFallback: false });
    };

    const isMediaInViewport = () => {
      const rect = mediaContainer.getBoundingClientRect();
      if (rect.height <= 0) {
        return false;
      }
      const vh = window.innerHeight || document.documentElement.clientHeight || 0;
      const visibleHeight = Math.min(rect.bottom, vh) - Math.max(rect.top, 0);
      return visibleHeight / rect.height >= 0.25;
    };

    video.addEventListener('click', () => {
      if (isActivelyPlaying()) {
        userPaused = true;
        video.pause();
        syncButtons();
      } else {
        startPlayback({ allowMutedFallback: true });
      }
    });

    if (muteBtn) {
      muteBtn.addEventListener('click', () => {
        video.muted = !video.muted;
        if (!video.muted && !isActivelyPlaying()) {
          startPlayback({ allowMutedFallback: true });
        }
        syncButtons();
      });
    }

    if (playBtn) {
      playBtn.addEventListener('click', () => {
        if (isActivelyPlaying()) {
          userPaused = true;
          video.pause();
          syncButtons();
        } else {
          startPlayback({ allowMutedFallback: true });
        }
      });
    }

    langButtons.forEach((btn) => {
      btn.addEventListener('click', () => {
        const src = btn.getAttribute('data-video-src');
        if (!src) {
          return;
        }
        const source = video.querySelector('source');
        const shouldResume = isActivelyPlaying() || !userPaused;
        if (source) {
          source.setAttribute('src', src);
        }
        video.setAttribute('src', src);
        video.load();
        if (shouldResume) {
          startPlayback({ allowMutedFallback: true });
        }
        langButtons.forEach((b) => b.classList.toggle('is-active', b === btn));
        syncButtons();
      });
    });

    ['playing', 'play', 'pause', 'waiting', 'stalled', 'canplay', 'loadeddata', 'ended', 'error'].forEach((evt) => {
      video.addEventListener(evt, syncButtons);
    });

    const sourceEl = video.querySelector('source');
    if (sourceEl) {
      sourceEl.addEventListener('error', syncButtons);
    }

    ensureMediaReady();
    syncButtons();

    if (!isMotionDisabled() && typeof IntersectionObserver !== 'undefined') {
      activeFilmObserver = new IntersectionObserver(
        (entries) => {
          entries.forEach((entry) => {
            if (entry.intersectionRatio >= 0.25) {
              if (wasPlayingBeforeExit || !isActivelyPlaying()) {
                attemptAutoplay();
              }
              wasPlayingBeforeExit = false;
              return;
            }
            if (isActivelyPlaying() && entry.intersectionRatio < 0.15) {
              wasPlayingBeforeExit = true;
              video.pause();
            }
          });
        },
        { threshold: [0, 0.15, 0.25, 0.5] }
      );
      activeFilmObserver.observe(mediaContainer);

      if (isMediaInViewport()) {
        attemptAutoplay();
      }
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
