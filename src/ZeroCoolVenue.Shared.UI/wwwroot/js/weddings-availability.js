(() => {
  const MONTH_NAMES = [
    'January',
    'February',
    'March',
    'April',
    'May',
    'June',
    'July',
    'August',
    'September',
    'October',
    'November',
    'December'
  ];

  function isMotionDisabled() {
    const shell = document.querySelector('.venue-shell');
    if (shell && shell.classList.contains('no-animations')) {
      return true;
    }
    return Boolean(window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches);
  }

  function formatDateKey(date) {
    const year = date.getFullYear();
    const month = String(date.getMonth() + 1).padStart(2, '0');
    const day = String(date.getDate()).padStart(2, '0');
    return `${year}-${month}-${day}`;
  }

  function formatDisplayDate(dateKey) {
    const parts = dateKey.split('-').map(Number);
    const date = new Date(parts[0], parts[1] - 1, parts[2]);
    return new Intl.DateTimeFormat('en-US', {
      weekday: 'long',
      month: 'long',
      day: 'numeric',
      year: 'numeric'
    }).format(date);
  }

  function formatShortDate(dateKey) {
    const parts = dateKey.split('-').map(Number);
    const date = new Date(parts[0], parts[1] - 1, parts[2]);
    return new Intl.DateTimeFormat('en-US', {
      month: 'long',
      day: 'numeric',
      year: 'numeric'
    }).format(date);
  }

  function initAvailabilityCalendar() {
    const checker = document.querySelector('#pricing-availability-checker');
    if (!checker || checker.dataset.calendarBound === 'true') {
      return;
    }

    const calendarGrid = document.querySelector('#pricing-calendar-grid');
    const yearTrigger = document.querySelector('#pricing-calendar-year-trigger');
    const yearMenu = document.querySelector('#pricing-calendar-year-menu');
    const monthTrigger = document.querySelector('#pricing-calendar-month-trigger');
    const monthMenu = document.querySelector('#pricing-calendar-month-menu');
    const resultsEl = document.querySelector('#pricing-availability-results');
    const checkBtn = document.querySelector('#pricing-check-availability');
    const responseSection = document.querySelector('#pricing-availability-response');
    const availablePanel = document.querySelector('#pricing-availability-available');
    const unavailablePanel = document.querySelector('#pricing-availability-unavailable');
    const availableBookTour = document.querySelector('#available-book-tour');
    const availableReserveDate = document.querySelector('#available-reserve-date');
    const availableInquireDate = document.querySelector('#available-inquire-date');
    const nearbyDateOptions = document.querySelector('#nearby-date-options');
    const findAnotherBtn = document.querySelector('#availability-find-another');
    const tourAnywayLink = document.querySelector('#availability-tour-anyway');
    const inquireAnywayLink = document.querySelector('#availability-inquire-anyway');

    if (
      !calendarGrid ||
      !yearTrigger ||
      !yearMenu ||
      !monthTrigger ||
      !monthMenu ||
      !resultsEl ||
      !checkBtn ||
      !responseSection ||
      !availablePanel ||
      !unavailablePanel ||
      !nearbyDateOptions
    ) {
      return;
    }

    checker.dataset.calendarBound = 'true';

    const today = new Date();
    const currentYear = today.getFullYear();
    const years = Array.from({ length: 6 }, (_, i) => currentYear + i);

    let selectedYear = currentYear;
    let selectedMonth = today.getMonth();
    let selectedDate = '';
    let openPicker = '';
    let availabilityState = 'idle';
    let activeYearIndex = 0;
    let activeMonthIndex = selectedMonth;

    const reservedDates = new Set();
    const loadedMonths = new Set();

    const renderMessage = (message) => {
      resultsEl.textContent = '';
      const p = document.createElement('p');
      p.className = 'availability-results__empty';
      p.textContent = message;
      resultsEl.appendChild(p);
    };

    const renderSelectedDateCard = () => {
      resultsEl.textContent = '';
      if (!selectedDate) {
        return;
      }

      const card = document.createElement('article');
      card.className = 'availability-slot';
      const strong = document.createElement('strong');
      strong.textContent = 'Selected event date';
      const p = document.createElement('p');
      p.textContent = formatDisplayDate(selectedDate);
      card.appendChild(strong);
      card.appendChild(p);
      resultsEl.appendChild(card);
    };

    const resetResponse = () => {
      availabilityState = 'idle';
      responseSection.classList.remove('is-visible', 'is-available', 'is-unavailable');
      responseSection.hidden = true;
      availablePanel.hidden = true;
      unavailablePanel.hidden = true;
      nearbyDateOptions.textContent = '';
    };

    const smoothRevealResponse = () => {
      responseSection.hidden = false;
      window.requestAnimationFrame(() => {
        responseSection.classList.add('is-visible');
        window.setTimeout(() => {
          responseSection.scrollIntoView({ behavior: isMotionDisabled() ? 'auto' : 'smooth', block: 'start' });
        }, 120);
      });
    };

    const closePickers = () => {
      openPicker = '';
      yearTrigger.setAttribute('aria-expanded', 'false');
      monthTrigger.setAttribute('aria-expanded', 'false');
      yearMenu.classList.remove('is-open');
      monthMenu.classList.remove('is-open');
    };

    const populateSelectors = () => {
      yearTrigger.textContent = String(selectedYear);
      monthTrigger.textContent = MONTH_NAMES[selectedMonth];

      yearMenu.textContent = '';
      years.forEach((yr, idx) => {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.setAttribute('role', 'option');
        btn.setAttribute('aria-selected', yr === selectedYear ? 'true' : 'false');
        btn.dataset.value = String(yr);
        btn.className = 'availability-picker__option';
        if (yr === selectedYear) btn.classList.add('is-selected');
        if (idx === activeYearIndex) btn.classList.add('is-active');
        btn.textContent = String(yr);
        yearMenu.appendChild(btn);
      });

      monthMenu.textContent = '';
      MONTH_NAMES.forEach((label, idx) => {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.setAttribute('role', 'option');
        btn.setAttribute('aria-selected', idx === selectedMonth ? 'true' : 'false');
        btn.dataset.value = String(idx);
        btn.className = 'availability-picker__option';
        if (idx === selectedMonth) btn.classList.add('is-selected');
        if (idx === activeMonthIndex) btn.classList.add('is-active');
        btn.textContent = label;
        monthMenu.appendChild(btn);
      });
    };

    const togglePicker = (picker) => {
      const next = openPicker === picker ? '' : picker;
      closePickers();

      if (next === 'year') {
        openPicker = 'year';
        activeYearIndex = Math.max(0, years.indexOf(selectedYear));
        yearTrigger.setAttribute('aria-expanded', 'true');
        yearMenu.classList.add('is-open');
      } else if (next === 'month') {
        openPicker = 'month';
        activeMonthIndex = selectedMonth;
        monthTrigger.setAttribute('aria-expanded', 'true');
        monthMenu.classList.add('is-open');
      }

      populateSelectors();
    };

    const renderCalendar = () => {
      const monthStart = new Date(selectedYear, selectedMonth, 1);
      const monthEnd = new Date(selectedYear, selectedMonth + 1, 0);
      const firstWeekday = monthStart.getDay();
      const daysInMonth = monthEnd.getDate();
      const todayKey = formatDateKey(today);

      calendarGrid.textContent = '';

      for (let i = 0; i < firstWeekday; i += 1) {
        const filler = document.createElement('span');
        filler.className = 'availability-calendar__empty';
        filler.setAttribute('aria-hidden', 'true');
        calendarGrid.appendChild(filler);
      }

      for (let day = 1; day <= daysInMonth; day += 1) {
        const date = new Date(selectedYear, selectedMonth, day);
        const dateKey = formatDateKey(date);
        const isPast = dateKey < todayKey;
        const isReserved = reservedDates.has(dateKey);
        const isSelected = dateKey === selectedDate;

        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'availability-calendar__day';
        btn.textContent = String(day);
        btn.dataset.date = dateKey;
        btn.disabled = isPast;
        btn.setAttribute('aria-label', formatDisplayDate(dateKey));

        if (!isPast) {
          btn.classList.add(isReserved ? 'is-unavailable' : 'is-available');
        }

        if (isSelected) {
          btn.classList.add('is-selected');
          btn.setAttribute('aria-pressed', 'true');
          if (availabilityState === 'available') {
            btn.classList.add('is-confirmed');
          }
        }

        if (dateKey === todayKey) {
          btn.classList.add('is-today');
        }

        btn.addEventListener('click', () => {
          selectedDate = dateKey;
          resetResponse();
          renderCalendar();
          renderSelectedDateCard();
        });

        calendarGrid.appendChild(btn);
      }
    };

    const loadMonthAvailability = async () => {
      const monthNumber = selectedMonth + 1;
      const cacheKey = `${selectedYear}-${monthNumber}`;
      if (loadedMonths.has(cacheKey)) {
        return;
      }

      try {
        const response = await fetch(`/api/availability/month?year=${encodeURIComponent(selectedYear)}&month=${encodeURIComponent(monthNumber)}`);
        if (!response.ok) {
          return;
        }
        const payload = await response.json();
        const dates = Array.isArray(payload && payload.reservedDates) ? payload.reservedDates : [];
        dates.forEach((d) => {
          if (typeof d === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(d)) {
            reservedDates.add(d);
          }
        });
        loadedMonths.add(cacheKey);
        renderCalendar();
      } catch {
        // Leave calendar usable; single-date check will handle live status.
      }
    };

    const renderNearbyDates = (dates) => {
      nearbyDateOptions.textContent = '';
      if (!Array.isArray(dates) || dates.length === 0) {
        const empty = document.createElement('p');
        empty.className = 'nearby-dates-panel__empty';
        empty.textContent = 'We do not have nearby online suggestions right this moment, but we can still help you find another beautiful date.';
        nearbyDateOptions.appendChild(empty);
        return;
      }

      dates.forEach((dateKey) => {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'nearby-date';
        btn.dataset.date = dateKey;
        btn.textContent = formatShortDate(dateKey);
        btn.addEventListener('click', () => {
          const parts = dateKey.split('-').map(Number);
          selectedDate = dateKey;
          selectedYear = parts[0];
          selectedMonth = parts[1] - 1;
          populateSelectors();
          renderSelectedDateCard();
          renderCalendar();
          void loadMonthAvailability();
          void runAvailabilityCheck();
        });
        nearbyDateOptions.appendChild(btn);
      });
    };

    const runAvailabilityCheck = async () => {
      if (!selectedDate) {
        renderMessage('Choose a date first.');
        return;
      }

      try {
        const response = await fetch(`/api/availability?date=${encodeURIComponent(selectedDate)}`);
        const payload = await response.json().catch(() => null);
        if (!response.ok || !payload) {
          renderMessage((payload && payload.detail) || 'Unable to check live availability right now.');
          return;
        }

        const isAvailable = Boolean(payload.isAvailable);
        availabilityState = isAvailable ? 'available' : 'unavailable';
        responseSection.classList.remove('is-available', 'is-unavailable');
        availablePanel.hidden = !isAvailable;
        unavailablePanel.hidden = isAvailable;

        const encodedDate = encodeURIComponent(selectedDate);
        if (isAvailable) {
          responseSection.classList.add('is-available');
          if (availableBookTour) availableBookTour.setAttribute('href', `/book-a-tour?date=${encodedDate}`);
          if (availableReserveDate) availableReserveDate.setAttribute('href', `/payment?date=${encodedDate}`);
          if (availableInquireDate) availableInquireDate.setAttribute('href', `/availability?date=${encodedDate}`);
        } else {
          reservedDates.add(selectedDate);
          responseSection.classList.add('is-unavailable');
          if (tourAnywayLink) tourAnywayLink.setAttribute('href', `/book-a-tour?date=${encodedDate}`);
          if (inquireAnywayLink) inquireAnywayLink.setAttribute('href', `/availability?date=${encodedDate}`);
          renderNearbyDates(payload.nearbyAvailableDates || []);
        }

        renderCalendar();
        smoothRevealResponse();
      } catch {
        renderMessage('Unable to check live availability right now.');
      }
    };

    const handlePickerKeydown = (picker, event) => {
      if (event.key === 'ArrowDown') {
        event.preventDefault();
        if (!openPicker) {
          togglePicker(picker);
          return;
        }
        if (picker === 'year') activeYearIndex = Math.min(years.length - 1, activeYearIndex + 1);
        if (picker === 'month') activeMonthIndex = Math.min(MONTH_NAMES.length - 1, activeMonthIndex + 1);
        populateSelectors();
      } else if (event.key === 'ArrowUp') {
        event.preventDefault();
        if (!openPicker) {
          togglePicker(picker);
          return;
        }
        if (picker === 'year') activeYearIndex = Math.max(0, activeYearIndex - 1);
        if (picker === 'month') activeMonthIndex = Math.max(0, activeMonthIndex - 1);
        populateSelectors();
      } else if (event.key === 'Enter') {
        event.preventDefault();
        if (!openPicker) {
          togglePicker(picker);
        } else {
          if (picker === 'year') selectedYear = years[activeYearIndex] ?? selectedYear;
          if (picker === 'month') selectedMonth = activeMonthIndex;
          resetResponse();
          populateSelectors();
          renderCalendar();
          void loadMonthAvailability();
          closePickers();
        }
      } else if (event.key === 'Escape') {
        closePickers();
      }
    };

    yearTrigger.addEventListener('click', () => togglePicker('year'));
    monthTrigger.addEventListener('click', () => togglePicker('month'));
    yearTrigger.addEventListener('keydown', (e) => handlePickerKeydown('year', e));
    monthTrigger.addEventListener('keydown', (e) => handlePickerKeydown('month', e));
    checkBtn.addEventListener('click', () => {
      void runAvailabilityCheck();
    });

    yearMenu.addEventListener('click', (event) => {
      const target = event.target;
      if (!(target instanceof HTMLButtonElement)) return;
      selectedYear = Number(target.dataset.value);
      resetResponse();
      populateSelectors();
      renderCalendar();
      void loadMonthAvailability();
      closePickers();
    });

    monthMenu.addEventListener('click', (event) => {
      const target = event.target;
      if (!(target instanceof HTMLButtonElement)) return;
      selectedMonth = Number(target.dataset.value);
      resetResponse();
      populateSelectors();
      renderCalendar();
      void loadMonthAvailability();
      closePickers();
    });

    document.addEventListener('click', (event) => {
      if (event.target instanceof Node && !checker.contains(event.target)) {
        closePickers();
      }
    });

    if (findAnotherBtn) {
      findAnotherBtn.addEventListener('click', () => {
        checker.scrollIntoView({ behavior: isMotionDisabled() ? 'auto' : 'smooth', block: 'start' });
        window.setTimeout(() => yearTrigger.focus(), 160);
      });
    }

    populateSelectors();
    renderSelectedDateCard();
    renderCalendar();
    void loadMonthAvailability();
  }

  function initVenueCardReveals() {
    const cards = Array.from(document.querySelectorAll('.pricing-page .venue-card'));
    if (
      cards.length === 0 ||
      isMotionDisabled() ||
      window.innerWidth <= 767 ||
      typeof IntersectionObserver === 'undefined'
    ) {
      return;
    }

    const observer = new IntersectionObserver(
      (entries) => {
        entries.forEach((entry) => {
          if (!entry.isIntersecting) return;
          entry.target.classList.add('is-in-view');
          observer.unobserve(entry.target);
        });
      },
      { threshold: 0.25, rootMargin: '0px 0px -6% 0px' }
    );

    cards.forEach((card) => {
      if (!card.classList.contains('is-in-view')) {
        card.classList.add('is-animation-ready');
        observer.observe(card);
      }
    });
  }

  function initWeddingsPage() {
    initAvailabilityCalendar();
    initVenueCardReveals();
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', initWeddingsPage, { once: true });
  } else {
    initWeddingsPage();
  }

  if (window.Blazor && typeof window.Blazor.addEventListener === 'function') {
    window.Blazor.addEventListener('enhancedload', initWeddingsPage);
  } else {
    window.addEventListener('load', () => {
      if (window.Blazor && typeof window.Blazor.addEventListener === 'function') {
        window.Blazor.addEventListener('enhancedload', initWeddingsPage);
      }
    }, { once: true });
  }
})();
