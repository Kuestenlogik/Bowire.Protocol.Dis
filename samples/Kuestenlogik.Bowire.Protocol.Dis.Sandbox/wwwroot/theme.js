// Copyright 2026 Küstenlogik
// SPDX-License-Identifier: Apache-2.0
//
// Light, dark or the system's choice, as in Bowire. Loaded in <head> so the
// page never flashes the wrong theme. The choice stays in this browser;
// "system" follows the system live and is dark where it says nothing.

(function () {
  const key = 'dis-sandbox-theme';
  const query = window.matchMedia('(prefers-color-scheme: light)');

  function mode() {
    const stored = localStorage.getItem(key);
    return stored === 'light' || stored === 'dark' ? stored : 'system';
  }

  function resolved() {
    const m = mode();
    if (m !== 'system') return m;
    return query.matches ? 'light' : 'dark';
  }

  function apply() {
    const theme = resolved();
    if (document.documentElement.dataset.theme === theme) return;
    document.documentElement.dataset.theme = theme;
    window.dispatchEvent(new CustomEvent('sandbox-theme', { detail: theme }));
  }

  query.addEventListener('change', () => { if (mode() === 'system') apply(); });

  window.sandboxTheme = {
    mode,
    resolved,
    set(m) {
      if (m === 'light' || m === 'dark') localStorage.setItem(key, m);
      else localStorage.removeItem(key);
      apply();
    },
  };
  apply();
})();
