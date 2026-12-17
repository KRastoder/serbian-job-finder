const AUTO_REFRESH_MS = 60_000;
const LIVE_REFRESH_MS = 15_000;
const STREAM_FALLBACK_MS = 120_000;
const STREAM_RETRY_BASE_MS = 5_000;
const STREAM_RETRY_MAX_MS = 60_000;
const REFRESH_FOLLOW_UP_MS = 2_000;
const MAX_REFRESH_FOLLOW_UPS = 15;
const REQUEST_TIMEOUT_MS = 25_000;
const ALL_LEVELS = ["intern", "junior", "medior", "senior"];
const DAY_OPTIONS = [0, 7, 14, 30, 365];
const DEFAULT_DAYS = 7;
const DEFAULT_SORT = "newest";
const PREFS_VERSION = "2";
const LOCATION_IDS = ["sve", "beograd", "novi-sad", "nis", "kragujevac", "remote", "inostranstvo"];
const WORK_IDS = ["sve", "remote", "hybrid", "onsite"];
const SORT_IDS = ["newest", "local"];
const RENDER_CHUNK = 60;

const LEVEL_LABELS = {
  intern: "Praksa",
  junior: "Junior",
  medior: "Medior",
  senior: "Senior"
};

const LOCATION_LABELS = {
  sve: "Sve lokacije",
  beograd: "Beograd",
  "novi-sad": "Novi Sad",
  nis: "Niš",
  kragujevac: "Kragujevac",
  remote: "Remote",
  inostranstvo: "Inostranstvo"
};

const WORK_LABELS = {
  sve: "Svi načini",
  remote: "Remote",
  hybrid: "Hibrid",
  onsite: "Na lokaciji"
};

const SORT_LABELS = {
  local: "Lokalno prvo",
  newest: "Najnovije prvo"
};

const WORK_MODE_LABELS = {
  remote: "Remote",
  hybrid: "Hibrid",
  "on-site": "Na lokaciji"
};

const DAY_PHRASES = {
  0: "danas",
  7: "u poslednjih 7 dana",
  14: "u poslednje 2 nedelje",
  30: "u poslednjih mesec dana",
  365: "u poslednjih godinu dana"
};

// Serbian month names are written out by hand so dates never depend on the
// browser locale (which can switch to Cyrillic or English month names).
const MONTHS_SHORT = [
  "jan.", "feb.", "mar.", "apr.", "maj", "jun",
  "jul", "avg.", "sep.", "okt.", "nov.", "dec."
];

const MONTHS_FULL = [
  "januar", "februar", "mart", "april", "maj", "jun",
  "jul", "avgust", "septembar", "oktobar", "novembar", "decembar"
];

const WEEKDAYS = [
  "nedelja", "ponedeljak", "utorak", "sreda", "četvrtak", "petak", "subota"
];

const SOURCES = [
  ["helloworld", "HelloWorld"],
  ["infostud", "Infostud"],
  ["joberty", "Joberty"],
  ["linkedin", "LinkedIn"],
  ["jooble", "Jooble"],
  ["wwr", "We Work Remotely"],
  ["remoteok", "Remote OK"],
  ["jobicy", "Jobicy"]
];

const THEME_COLORS = {
  light: "#f4efe4",
  dark: "#14120f"
};

const state = {
  roles: [],
  controller: null,
  activeRequest: 0,
  lastQuery: null,
  queryKey: null,
  signature: "",
  jobIds: new Set(),
  visibleJobs: [],
  renderedCount: 0,
  freshIds: new Set(),
  hasResults: false,
  loading: false,
  silentRequest: false,
  requestTrigger: "search",
  refreshing: false,
  refreshFollowUps: 0,
  pendingUpdateToast: false,
  lastError: false,
  freshnessError: false,
  lastFetchedAt: null,
  lastAttemptAt: 0,
  consecutiveErrors: 0,
  etag: null,
  etagKey: null,
  stream: null,
  streamKey: null,
  streamOpen: false,
  streamRetryTimer: null,
  streamAttempts: 0,
  streamRefreshPending: false,
  pendingPayload: null,
  pendingNewIds: new Set(),
  lastRenderedDay: null,
  dayGroups: new Map(),
  resultCount: 0,
  sheetDirty: false,
  autoTimer: null,
  filterTimer: null,
  toastTimer: null
};

const elements = {
  card: document.querySelector(".finder"),
  form: document.querySelector("#search-form"),
  role: document.querySelector("#role"),
  location: document.querySelector("#location"),
  work: document.querySelector("#work"),
  sort: document.querySelector("#sort"),
  levelInputs: [...document.querySelectorAll('input[name="level"]')],
  levelAll: document.querySelector("#level-all"),
  dayInputs: [...document.querySelectorAll('input[name="days"]')],
  button: document.querySelector("#search-button"),
  buttonLabel: document.querySelector(".search-button-label"),
  searchState: document.querySelector("#search-state"),
  progress: document.querySelector("#progress"),
  resultsHead: document.querySelector("#results-head"),
  dateline: document.querySelector("#results-dateline"),
  resultsKicker: document.querySelector("#results-kicker"),
  resultsTitle: document.querySelector("#results-heading"),
  resultsSub: document.querySelector("#results-sub"),
  sourceChips: document.querySelector("#source-chips"),
  sourceNote: document.querySelector("#source-note"),
  status: document.querySelector("#status"),
  jobs: document.querySelector("#jobs"),
  loadMoreWrap: document.querySelector("#load-more-wrap"),
  loadMore: document.querySelector("#load-more"),
  freshness: document.querySelector("#freshness"),
  syncLine: document.querySelector(".sync-line"),
  updateButton: document.querySelector("#update-button"),
  updateButtonLabel: document.querySelector(".update-button-label"),
  toast: document.querySelector("#toast"),
  srStatus: document.querySelector("#sr-status"),
  themeToggle: document.querySelector("#theme-toggle"),
  themeColor: document.querySelector("#theme-color"),
  rail: document.querySelector(".rail"),
  finderFoot: document.querySelector(".finder-foot"),
  filterToggle: document.querySelector("#filter-toggle"),
  filterCount: document.querySelector("#filter-count"),
  filterSheet: document.querySelector("#filter-sheet"),
  filterSheetSlot: document.querySelector("#filter-sheet-slot"),
  filterSheetClose: document.querySelector("#filter-sheet-close"),
  filterSheetApply: document.querySelector("#filter-sheet-apply"),
  newPill: document.querySelector("#new-pill"),
  newPillLabel: document.querySelector("#new-pill-label"),
  jobTemplate: document.querySelector("#job-template"),
  skeletonTemplate: document.querySelector("#skeleton-template")
};

const fallbackRoles = [
  ["all", "Svi IT poslovi"],
  ["full-stack", "Full Stack programer"],
  ["frontend", "Frontend programer"],
  ["backend", "Backend programer"],
  ["mobile", "Mobile programer"],
  ["devops", "DevOps / SRE"],
  ["qa", "QA / testiranje"],
  ["data", "Podaci / AI / ML"],
  ["security", "Bezbednost"],
  ["design", "UX / UI dizajn"],
  ["product", "Proizvod / projektni menadžment"]
];

function normalizeLevels(value) {
  const values = Array.isArray(value) ? value : String(value || "").split(",");
  const selected = new Set(
    values
      .map((item) => item.trim().toLowerCase())
      .filter((item) => ALL_LEVELS.includes(item))
  );

  return ALL_LEVELS.filter((level) => selected.has(level));
}

function normalizeChoice(value, allowed) {
  const key = String(value || "").trim().toLowerCase();
  return allowed.includes(key) ? key : allowed[0];
}

function normalizeDays(value) {
  const parsed = value === null || value === undefined || value === "" ? NaN : Number(value);

  // "24 sata" (days=1) is no longer a separate UI option. Map old links and
  // saved preferences to "Danas" so they still open the live lane; the API
  // keeps accepting days=1 for rolling-24h callers.
  if (parsed === 1) {
    return 0;
  }

  return DAY_OPTIONS.includes(parsed) ? parsed : DEFAULT_DAYS;
}

function storedPreferences() {
  try {
    // Version 1 stored the old "Mesec" + "Lokalno prvo" defaults for every
    // visitor. Ignore those two values once so the newer, fresher defaults
    // apply, while keeping role, location, work and level preferences.
    const current = window.localStorage.getItem("sjf-prefs-version") === PREFS_VERSION;
    const rawDays = current ? window.localStorage.getItem("sjf-days") : null;
    const parsedDays = rawDays === null || rawDays === "" ? NaN : Number(rawDays);

    return {
      role: window.localStorage.getItem("sjf-role"),
      location: window.localStorage.getItem("sjf-location"),
      work: window.localStorage.getItem("sjf-work"),
      sort: current ? window.localStorage.getItem("sjf-sort") : null,
      levels: window.localStorage.getItem("sjf-levels"),
      days: parsedDays
    };
  } catch {
    return {};
  }
}

function initialPreferences() {
  const params = new URLSearchParams(window.location.search);
  const stored = storedPreferences();
  const rawDays = params.has("days") ? params.get("days") : stored.days;
  const dayValue = normalizeDays(rawDays);
  const levelValue = params.has("levels") ? params.get("levels") : stored.levels;
  const locationValue = params.has("location") ? params.get("location") : stored.location;
  const workValue = params.has("work") ? params.get("work") : stored.work;
  const sortValue = params.has("sort")
    ? params.get("sort")
    : stored.sort || (dayValue <= 1 ? "newest" : DEFAULT_SORT);

  return {
    role: params.get("role") || stored.role || "all",
    location: normalizeChoice(locationValue, LOCATION_IDS),
    work: normalizeChoice(workValue, WORK_IDS),
    sort: normalizeChoice(sortValue, SORT_IDS),
    levels: normalizeLevels(levelValue),
    days: dayValue
  };
}

function applyPreferences(preferences) {
  const role = state.roles.some((item) => item.id === preferences.role)
    ? preferences.role
    : "all";
  elements.role.value = role;
  elements.location.value = normalizeChoice(preferences.location, LOCATION_IDS);
  elements.work.value = normalizeChoice(preferences.work, WORK_IDS);
  elements.sort.value = normalizeChoice(preferences.sort, SORT_IDS);

  const selectedLevels = new Set(preferences.levels || []);
  const allLevels = selectedLevels.size === 0 || selectedLevels.size === ALL_LEVELS.length;
  elements.levelAll.checked = allLevels;
  elements.levelInputs.forEach((input) => {
    input.checked = !allLevels && selectedLevels.has(input.value);
  });

  const days = normalizeDays(preferences.days);
  elements.dayInputs.forEach((input) => {
    input.checked = Number(input.value) === days;
  });
}

function readQuery() {
  const checkedLevels = elements.levelInputs
    .filter((input) => input.checked)
    .map((input) => input.value);
  const checkedDays = elements.dayInputs.find((input) => input.checked);
  const levels = checkedLevels.length === 0 || checkedLevels.length === ALL_LEVELS.length
    ? []
    : ALL_LEVELS.filter((level) => checkedLevels.includes(level));

  return {
    role: elements.role.value || "all",
    location: normalizeChoice(elements.location.value, LOCATION_IDS),
    work: normalizeChoice(elements.work.value, WORK_IDS),
    sort: normalizeChoice(elements.sort.value, SORT_IDS),
    levels,
    days: checkedDays ? Number(checkedDays.value) : DEFAULT_DAYS
  };
}

function queryKey(query) {
  return `${query.role}|${query.location}|${query.work}|${query.sort}|${query.days}|${query.levels.join(",")}`;
}

function buildQueryString(query, refresh) {
  const params = new URLSearchParams({
    role: query.role,
    location: query.location,
    work: query.work,
    sort: query.sort,
    days: String(query.days)
  });

  if (query.levels.length > 0) {
    params.set("levels", query.levels.join(","));
  }

  if (refresh) {
    params.set("refresh", "true");
  }

  return params.toString();
}

function buildStreamQueryString(query) {
  return new URLSearchParams({
    role: query.role,
    days: String(query.days)
  }).toString();
}

function rememberQuery(query) {
  try {
    window.localStorage.setItem("sjf-prefs-version", PREFS_VERSION);
    window.localStorage.setItem("sjf-role", query.role);
    window.localStorage.setItem("sjf-days", String(query.days));
    window.localStorage.setItem("sjf-location", query.location);
    window.localStorage.setItem("sjf-work", query.work);
    window.localStorage.setItem("sjf-sort", query.sort);

    if (query.levels.length > 0) {
      window.localStorage.setItem("sjf-levels", query.levels.join(","));
    } else {
      window.localStorage.removeItem("sjf-levels");
    }
  } catch {
    // Storage can be blocked; searching still works.
  }

  const url = new URL(window.location.href);
  url.searchParams.set("role", query.role);
  url.searchParams.set("days", String(query.days));

  if (query.location !== "sve") {
    url.searchParams.set("location", query.location);
  } else {
    url.searchParams.delete("location");
  }

  if (query.work !== "sve") {
    url.searchParams.set("work", query.work);
  } else {
    url.searchParams.delete("work");
  }

  if (query.sort !== DEFAULT_SORT) {
    url.searchParams.set("sort", query.sort);
  } else {
    url.searchParams.delete("sort");
  }

  if (query.levels.length > 0) {
    url.searchParams.set("levels", query.levels.join(","));
  } else {
    url.searchParams.delete("levels");
  }

  window.history.replaceState(null, "", url);
  updateFilterToggle();
}

function scheduleFilterSearch() {
  window.clearTimeout(state.filterTimer);

  const query = readQuery();
  rememberQuery(query);

  if (elements.filterSheet?.open) {
    state.sheetDirty = true;
    updateSheetApplyLabel(true);
  }

  // Coalesce rapid taps on level and date pills into one request.
  state.filterTimer = window.setTimeout(() => {
    state.filterTimer = null;
    const next = readQuery();
    rememberQuery(next);
    runSearch(next, {
      silent: state.hasResults,
      skeletons: !state.hasResults,
      trigger: "filter"
    });
  }, 220);
}

function roleLabel(role) {
  return state.roles.find((item) => item.id === role)?.label || "IT poslovi";
}

function describeQuery(query) {
  const parts = [];

  if (query.location !== "sve") {
    parts.push(LOCATION_LABELS[query.location] || query.location);
  }

  if (query.work !== "sve") {
    parts.push(WORK_LABELS[query.work] || query.work);
  }

  parts.push(
    query.levels.length === 0
      ? "Svi nivoi"
      : query.levels.map((level) => LEVEL_LABELS[level]).join(" · ")
  );
  parts.push(`objavljeno ${DAY_PHRASES[query.days] || DAY_PHRASES[DEFAULT_DAYS]}`);

  if (query.sort === "newest") {
    parts.push(SORT_LABELS.newest);
  }

  return parts.join(" · ");
}

function pluralCategory(count) {
  const value = Math.abs(Math.trunc(count));
  const mod10 = value % 10;
  const mod100 = value % 100;

  if (mod10 === 1 && mod100 !== 11) {
    return "one";
  }

  if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) {
    return "few";
  }

  return "many";
}

function pluralSr(count, forms) {
  return forms[pluralCategory(count)];
}

function positionsLabel(count) {
  return `${count} ${pluralSr(count, { one: "pozicija", few: "pozicije", many: "pozicija" })}`;
}

function morePositionsLabel(count) {
  const noun = count === 1
    ? "poziciju"
    : pluralSr(count, { one: "pozicija", few: "pozicije", many: "pozicija" });
  return `Prikaži još ${count} ${noun}`;
}

function newPositionsMessage(count) {
  const category = pluralCategory(count);

  if (category === "one") {
    return `Pojavila se ${count} nova pozicija.`;
  }

  if (category === "few") {
    return `Pojavile su se ${count} nove pozicije.`;
  }

  return `Pojavilo se ${count} novih pozicija.`;
}

function upToDateMessage(count) {
  if (count === 0) {
    return "Sve je ažurno — nema novih pozicija za ove filtere.";
  }

  const category = pluralCategory(count);

  if (category === "one") {
    return `Sve je ažurno — proverena je ${count} pozicija.`;
  }

  if (category === "few") {
    return `Sve je ažurno — proverene su ${count} pozicije.`;
  }

  return `Sve je ažurno — provereno je ${count} pozicija.`;
}

function workModeLabel(mode) {
  if (!mode) {
    return "";
  }

  return WORK_MODE_LABELS[String(mode).trim().toLowerCase()] || mode;
}

function startOfDay(input) {
  return new Date(input.getFullYear(), input.getMonth(), input.getDate());
}

function formatPosted(value) {
  if (!value) {
    return "Nedavno";
  }

  const date = new Date(value);

  if (Number.isNaN(date.getTime())) {
    return "Nedavno";
  }

  const days = Math.round((startOfDay(new Date()) - startOfDay(date)) / 86_400_000);

  if (days <= 0) {
    return "Danas";
  }

  if (days === 1) {
    return "Juče";
  }

  if (days < 7) {
    return `Pre ${days} dana`;
  }

  if (days < 30) {
    const weeks = Math.floor(days / 7);
    const unit = pluralSr(weeks, { one: "nedelju", few: "nedelje", many: "nedelja" });
    return `Pre ${weeks} ${unit}`;
  }

  const year = date.getFullYear() !== new Date().getFullYear()
    ? ` ${date.getFullYear()}.`
    : "";

  return `${date.getDate()}. ${MONTHS_SHORT[date.getMonth()]}${year}`;
}

function formatExactDate(value) {
  if (!value) {
    return "";
  }

  const date = new Date(value);

  if (Number.isNaN(date.getTime())) {
    return "";
  }

  return `${date.getDate()}. ${MONTHS_FULL[date.getMonth()]} ${date.getFullYear()}.`;
}

function formatDeadline(value) {
  if (!value) {
    return null;
  }

  const date = new Date(value);

  if (Number.isNaN(date.getTime()) || date < new Date()) {
    return null;
  }

  const year = date.getFullYear() !== new Date().getFullYear()
    ? ` ${date.getFullYear()}.`
    : "";

  return `Do ${date.getDate()}. ${MONTHS_SHORT[date.getMonth()]}${year}`;
}

function formatDateline(now = new Date()) {
  return `Beograd · ${WEEKDAYS[now.getDay()]}, ${now.getDate()}. ${MONTHS_FULL[now.getMonth()]} ${now.getFullYear()}.`;
}

function dayKeyFor(job) {
  if (!job.postedAt) {
    return "unknown";
  }

  const date = new Date(job.postedAt);

  if (Number.isNaN(date.getTime())) {
    return "unknown";
  }

  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, "0")}-${String(date.getDate()).padStart(2, "0")}`;
}

function dayLabelFor(job) {
  if (dayKeyFor(job) === "unknown") {
    return "Nedavno";
  }

  const date = new Date(job.postedAt);
  const days = Math.round((startOfDay(new Date()) - startOfDay(date)) / 86_400_000);

  if (days <= 0) {
    return "Danas";
  }

  if (days === 1) {
    return "Juče";
  }

  const year = date.getFullYear() !== new Date().getFullYear() ? ` ${date.getFullYear()}.` : "";
  return `${date.getDate()}. ${MONTHS_FULL[date.getMonth()]}${year}`;
}

function buildDayGroups(jobs) {
  const groups = new Map();

  for (const job of jobs) {
    const key = dayKeyFor(job);

    if (!groups.has(key)) {
      groups.set(key, {
        key,
        label: dayLabelFor(job),
        count: 0,
        today: dayLabelFor(job) === "Danas"
      });
    }

    groups.get(key).count += 1;
  }

  return groups;
}

function createDayRule(group) {
  const rule = document.createElement("div");
  rule.className = "day-rule";
  rule.dataset.day = group.key;

  if (group.today) {
    rule.dataset.today = "true";
  }

  const label = document.createElement("span");
  label.className = "day-label";
  label.textContent = group.label;

  const count = document.createElement("span");
  count.className = "day-count";
  count.textContent = positionsLabel(group.count);

  rule.append(label, count);
  return rule;
}

function updateFilterToggle() {
  if (!elements.filterToggle || !elements.filterCount) {
    return;
  }

  const query = readQuery();
  let count = 0;

  if (query.role !== "all") count += 1;
  if (query.location !== "sve") count += 1;
  if (query.work !== "sve") count += 1;
  if (query.levels.length > 0) count += 1;
  if (query.days !== DEFAULT_DAYS) count += 1;
  if (query.sort !== DEFAULT_SORT) count += 1;

  elements.filterCount.hidden = count === 0;
  elements.filterCount.textContent = String(count);
}

function resultApplyLabel(count) {
  if (!Number.isFinite(count) || count <= 0) {
    return "Prikaži rezultate";
  }

  const noun = pluralSr(count, { one: "poziciju", few: "pozicije", many: "pozicija" });
  return `Prikaži ${count} ${noun}`;
}

function updateSheetApplyLabel(pending = false) {
  if (!elements.filterSheetApply) {
    return;
  }

  if (pending) {
    elements.filterSheetApply.textContent = "Primenjujem filtere…";
    return;
  }

  elements.filterSheetApply.textContent = state.hasResults
    ? resultApplyLabel(state.resultCount)
    : "Prikaži rezultate";
}

function newPositionsPillLabel(count) {
  const category = pluralCategory(count);

  if (category === "one") {
    return `${count} nova pozicija · Prikaži`;
  }

  if (category === "few") {
    return `${count} nove pozicije · Prikaži`;
  }

  return `${count} novih pozicija · Prikaži`;
}

function clearPendingNew() {
  state.pendingPayload = null;
  state.pendingNewIds = new Set();

  if (elements.newPill) {
    elements.newPill.hidden = true;
  }
}

function scrollToResults() {
  if (!elements.resultsHead) {
    return;
  }

  const reduceMotion = window.matchMedia?.("(prefers-reduced-motion: reduce)").matches;
  const offset = window.matchMedia?.("(max-width: 900px)").matches ? 76 : 16;
  const top = elements.resultsHead.getBoundingClientRect().top + window.scrollY - offset;
  window.scrollTo({ top: Math.max(0, top), behavior: reduceMotion ? "auto" : "smooth" });
}

function driveStreamState() {
  const liveLane = isLiveQuery(state.lastQuery);
  const value = state.stream && state.streamOpen
    ? "live"
    : liveLane
      ? "polling"
      : "idle";

  if (document.body.dataset.stream !== value) {
    document.body.dataset.stream = value;
  }
}

function companyInitials(company) {
  const words = (company || "")
    .replace(/[^\p{L}\p{N}\s]/gu, " ")
    .split(/\s+/)
    .filter(Boolean);

  if (words.length === 0) {
    return "?";
  }

  if (words.length === 1) {
    return words[0].slice(0, 2).toUpperCase();
  }

  return `${words[0][0]}${words[1][0]}`.toUpperCase();
}

function syncBusyUi() {
  const lockControls = state.loading && !state.silentRequest;
  const searchBusy = lockControls && state.requestTrigger === "search";
  const updateBusy = lockControls && state.requestTrigger === "update";

  elements.card.classList.toggle("is-busy", state.loading);
  elements.progress.classList.toggle("is-active", lockControls);
  elements.button.classList.toggle("is-loading", searchBusy || updateBusy);
  elements.button.disabled = lockControls;
  elements.buttonLabel.textContent = searchBusy ? "Osvežavam…" : "Osveži pretragu";
  elements.updateButton.classList.toggle("is-busy", updateBusy);
  elements.updateButton.disabled = lockControls || !state.hasResults;
  elements.updateButtonLabel.textContent = updateBusy ? "Osvežavam…" : "Osveži";
  elements.role.disabled = lockControls;
  elements.location.disabled = lockControls;
  elements.work.disabled = lockControls;
  elements.levelInputs.forEach((input) => {
    input.disabled = lockControls;
  });
  elements.dayInputs.forEach((input) => {
    input.disabled = lockControls;
  });

  elements.syncLine.classList.toggle(
    "is-updating",
    state.loading && (state.silentRequest || updateBusy) || state.refreshing
  );

  elements.searchState.textContent = state.loading
    ? state.silentRequest
      ? "Proveravam nove pozicije…"
      : updateBusy
        ? "Preuzimam najnovije pozicije…"
        : "Pretražujem sajtove…"
    : state.lastError
      ? "Pretraga nije uspela"
      : state.freshnessError
        ? "Prikazujem poslednje rezultate"
        : state.hasResults
          ? "Rezultati uživo"
          : "Spremno za pretragu";
}

function renderSkeletons(count = 4) {
  hideLoadMore();
  const fragment = document.createDocumentFragment();

  for (let index = 0; index < count; index += 1) {
    fragment.append(elements.skeletonTemplate.content.firstElementChild.cloneNode(true));
  }

  elements.jobs.replaceChildren(fragment);
}

function renderSourcesLoading() {
  elements.sourceChips.replaceChildren(
    ...SOURCES.map(([id, label]) => {
      const chip = document.createElement("span");
      chip.className = "source-chip is-loading";
      chip.dataset.source = id;

      const dot = document.createElement("span");
      dot.className = "source-chip-dot";
      dot.setAttribute("aria-hidden", "true");

      const name = document.createElement("span");
      name.textContent = label;

      const count = document.createElement("span");
      count.className = "source-chip-count";
      count.textContent = "…";

      chip.append(dot, name, count);
      return chip;
    })
  );
}

function renderSources(sources) {
  elements.sourceChips.replaceChildren(
    ...sources.map((source) => {
      const chip = document.createElement("span");
      chip.className = "source-chip";
      chip.dataset.source = source.id;

      if (!source.enabled) {
        chip.classList.add("is-off");
      } else if (!source.ok) {
        chip.classList.add("is-error");
      }

      if (source.message) {
        chip.title = source.message;
      }

      const dot = document.createElement("span");
      dot.className = "source-chip-dot";
      dot.setAttribute("aria-hidden", "true");

      const label = document.createElement("span");
      label.textContent = source.label;

      const count = document.createElement("span");
      count.className = "source-chip-count";
      count.textContent = !source.enabled ? "isklj." : source.ok ? String(source.count) : "!";

      chip.append(dot, label, count);
      return chip;
    })
  );
}

function renderSourceNote(sources) {
  const messages = sources
    .filter((source) => source.enabled && !source.ok && source.message)
    .map((source) => source.message);

  if (messages.length === 0) {
    elements.sourceNote.hidden = true;
    elements.sourceNote.textContent = "";
    return;
  }

  elements.sourceNote.hidden = false;
  elements.sourceNote.textContent = messages.join(" ");
}

function renderEmpty(data, query) {
  const wrapper = document.createElement("div");
  wrapper.className = "empty-state";

  const icon = document.createElement("div");
  icon.className = "state-icon";
  icon.setAttribute("aria-hidden", "true");
  icon.innerHTML = '<svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"><circle cx="10.8" cy="10.8" r="6.7" /><path d="m16 16 4.2 4.2" /></svg>';

  const heading = document.createElement("h3");
  heading.textContent = "Ništa u ovom preseku.";

  const failed = data.sources.filter((source) => source.enabled && !source.ok);
  const roleText = query.role === "all"
    ? "IT pozicija"
    : `pozicija za ulogu „${roleLabel(query.role)}”`;

  const text = document.createElement("p");
  text.textContent = `Za izabrane filtere nema ${roleText}. Proširi pretragu ili ukloni neki filter.${failed.length > 0 ? " Neki sajtovi trenutno nisu dostupni." : ""}`;

  wrapper.append(icon, heading, text);

  const actions = document.createElement("div");
  actions.className = "empty-actions";

  const addAction = (label, mutate) => {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "recovery-button";
    button.textContent = label;
    button.addEventListener("click", () => {
      const next = { ...query, levels: [...query.levels] };
      mutate(next);
      applyPreferences(next);
      runSearch(readQuery(), { skeletons: true, trigger: "search" });
    });
    actions.append(button);
  };

  if (query.days < 30) {
    addAction(
      query.days === 0 ? "Proširi na nedelju dana" : "Proširi na mesec dana",
      (next) => {
        next.days = query.days === 0 ? 7 : 30;
      }
    );
  } else if (query.days === 30) {
    addAction("Proširi na godinu dana", (next) => {
      next.days = 365;
    });
  }

  if (query.levels.length > 0) {
    addAction("Prikaži sve nivoe", (next) => {
      next.levels = [];
    });
  }

  if (query.location !== "sve") {
    addAction("Prikaži sve lokacije", (next) => {
      next.location = "sve";
    });
  }

  if (query.work !== "sve") {
    addAction("Prikaži sve načine rada", (next) => {
      next.work = "sve";
    });
  }

  if (actions.childElementCount > 0) {
    wrapper.append(actions);
  }

  elements.jobs.replaceChildren(wrapper);
}

function createJob(job, index, freshIds) {
  const card = elements.jobTemplate.content.firstElementChild.cloneNode(true);
  // Estimated dates (Joberty) never count as fresh/new. A job is fresh when
  // it arrived since the previous poll or was really posted in the last 24h,
  // so the first load already highlights today's openings.
  const isNewArrival = freshIds.has(job.id) && !job.postedAtEstimated;
  const isRecent = job.isNew === true && !job.postedAtEstimated;
  const fresh = isNewArrival || isRecent;
  const level = ALL_LEVELS.includes(job.seniority) ? job.seniority : "medior";

  card.dataset.id = job.id;
  card.style.animationDelay = `${Math.min(index * 14, 180)}ms`;

  if (fresh) {
    card.classList.add("is-fresh");
  }

  const avatar = card.querySelector(".job-avatar");
  avatar.textContent = companyInitials(job.company);

  const companyName = job.company || "Firma nije navedena";

  const titleLink = card.querySelector(".job-title a");
  titleLink.href = job.url;
  titleLink.textContent = job.title;
  titleLink.setAttribute("aria-label", `${job.title} — ${companyName} (otvara se u novom tabu)`);

  card.querySelector(".job-company strong").textContent = companyName;

  const details = [];

  if (job.location) {
    details.push(job.location);
  }

  const mode = workModeLabel(job.workMode);

  if (mode && !(job.location && job.location.trim().toLowerCase() === mode.toLowerCase())) {
    details.push(mode);
  }

  card.querySelector(".job-location").textContent = details.join(" · ");

  const posted = card.querySelector(".job-posted");

  if (job.postedAt) {
    posted.dateTime = job.postedAt;
    const exact = formatExactDate(job.postedAt);
    posted.title = job.postedAtEstimated
      ? `Procenjeno objavljeno: ${exact}`
      : `Objavljeno: ${exact}`;
    posted.textContent = `${job.postedAtEstimated ? "≈ " : ""}${formatPosted(job.postedAt)}`;
  } else {
    posted.textContent = "Nedavno";
  }

  if (fresh) {
    const newBadge = card.querySelector(".new-badge");
    newBadge.classList.add("is-visible");
    newBadge.title = isNewArrival
      ? "Dodato od tvoje poslednje provere"
      : "Objavljeno u poslednja 24h";
  }

  const levelBadge = card.querySelector(".level-badge");
  levelBadge.dataset.level = level;
  levelBadge.textContent = LEVEL_LABELS[level] || "Medior";
  levelBadge.title = "Nivo je procenjen na osnovu naziva pozicije";

  const tags = card.querySelector(".job-tags");

  if (job.tags?.length) {
    for (const tag of job.tags.slice(0, 5)) {
      const tagElement = document.createElement("span");
      tagElement.className = "job-tag";
      tagElement.textContent = tag.length > 26 ? `${tag.slice(0, 25)}…` : tag;
      tags.append(tagElement);
    }
  } else {
    tags.remove();
  }

  const sourceBadge = card.querySelector(".source-badge");
  sourceBadge.dataset.source = job.sourceId;
  sourceBadge.querySelector(".source-badge-label").textContent = job.sourceLabel;

  if (job.salary) {
    const salary = card.querySelector(".job-salary");
    salary.textContent = job.salary;
    salary.hidden = false;
  }

  const deadline = formatDeadline(job.validThrough);

  if (deadline) {
    const deadlineElement = card.querySelector(".job-deadline");
    deadlineElement.textContent = deadline;
    deadlineElement.title = `Prijave do: ${formatExactDate(job.validThrough)}`;
    deadlineElement.hidden = false;
  }

  const apply = card.querySelector(".job-apply");
  apply.href = job.url;
  apply.setAttribute("aria-label", `Otvori oglas: ${job.title} — ${companyName} (otvara se u novom tabu)`);

  return card;
}

function hideLoadMore() {
  state.visibleJobs = [];
  state.renderedCount = 0;
  state.freshIds = new Set();
  state.lastRenderedDay = null;
  state.dayGroups = new Map();
  elements.loadMoreWrap.hidden = true;
}

function updateLoadMore() {
  const remaining = state.visibleJobs.length - state.renderedCount;

  if (remaining <= 0) {
    elements.loadMoreWrap.hidden = true;
    return;
  }

  const next = Math.min(RENDER_CHUNK, remaining);
  elements.loadMore.textContent = morePositionsLabel(next);
  elements.loadMoreWrap.hidden = false;
}

function renderJobSequence(jobs, freshIds, append) {
  // Newest-first feed reads like a daily paper: each posting date gets its own
  // ruled, sticky desk header. Local-first is a flat ranking, so no headers.
  const grouped = state.lastQuery?.sort === "newest";
  const fragment = document.createDocumentFragment();

  if (!append) {
    state.lastRenderedDay = null;
    state.dayGroups = grouped ? buildDayGroups(state.visibleJobs) : new Map();
  }

  jobs.forEach((job, index) => {
    if (grouped) {
      const key = dayKeyFor(job);

      if (key !== state.lastRenderedDay) {
        const label = dayLabelFor(job);
        const group = state.dayGroups.get(key) || {
          key,
          label,
          count: jobs.length,
          today: label === "Danas"
        };
        fragment.append(createDayRule(group));
        state.lastRenderedDay = key;
      }
    }

    fragment.append(createJob(job, index, freshIds));
  });

  if (append) {
    elements.jobs.append(fragment);
  } else {
    elements.jobs.replaceChildren(fragment);
  }
}

function appendJobs(jobs, freshIds) {
  renderJobSequence(jobs, freshIds, true);
}

function renderJobs(jobs, freshIds) {
  renderJobSequence(jobs, freshIds, false);
}

function updateFreshness() {
  if (!state.lastFetchedAt
    || state.loading
    || state.refreshing
    || state.freshnessError) {
    return;
  }

  const seconds = Math.max(0, Math.floor((Date.now() - state.lastFetchedAt.getTime()) / 1000));

  if (seconds < 5) {
    elements.freshness.textContent = "Upravo osveženo";
  } else if (seconds < 60) {
    elements.freshness.textContent = `Pre ${seconds} s`;
  } else if (seconds < 3_600) {
    elements.freshness.textContent = `Pre ${Math.floor(seconds / 60)} min`;
  } else {
    elements.freshness.textContent = "Pre više od sat vremena";
  }
}

function announce(message) {
  elements.srStatus.textContent = "";
  window.setTimeout(() => {
    elements.srStatus.textContent = message;
  }, 30);
}

function showToast(message, kind = "success") {
  window.clearTimeout(state.toastTimer);
  elements.toast.textContent = message;
  elements.toast.classList.toggle("is-error", kind === "error");
  elements.toast.classList.add("is-visible");

  state.toastTimer = window.setTimeout(() => {
    elements.toast.classList.remove("is-visible");
  }, 5_000);
}

function isLiveQuery(query) {
  return Boolean(query) && query.days <= 1;
}

function isStreamActive(query = state.lastQuery) {
  return Boolean(state.stream)
    && Boolean(query)
    && state.streamKey === queryKey(query);
}

function refreshIntervalFor(query = state.lastQuery, errors = state.consecutiveErrors) {
  // While SSE is connected it is the primary update path. Keep only a slow
  // fallback poll so a missed event cannot leave the page stale forever.
  if (isStreamActive(query)) {
    return STREAM_FALLBACK_MS;
  }

  const base = isLiveQuery(query) ? LIVE_REFRESH_MS : AUTO_REFRESH_MS;
  const backoff = Math.min(base * 2 ** Math.min(errors, 3), STREAM_FALLBACK_MS);
  const jittered = Math.round(backoff * (0.85 + Math.random() * 0.3));
  return Math.max(1_000, jittered);
}

function retryDelayLabel(query = state.lastQuery) {
  const milliseconds = refreshIntervalFor(query);

  if (milliseconds >= 60_000) {
    const minutes = Math.max(1, Math.round(milliseconds / 60_000));
    return minutes === 1 ? "minut" : `${minutes} minuta`;
  }

  return `${Math.max(1, Math.round(milliseconds / 1_000))} sekundi`;
}

function scheduleAuto(delay = refreshIntervalFor()) {
  window.clearTimeout(state.autoTimer);
  state.autoTimer = null;

  if (!state.hasResults) {
    return;
  }

  state.autoTimer = window.setTimeout(() => {
    if (document.visibilityState === "visible" && state.lastQuery) {
      // Let the server's stale-while-revalidate logic decide when to rebuild;
      // ordinary polls stay cheap and conditional (ETag/304).
      runSearch(state.lastQuery, {
        silent: true,
        trigger: "auto"
      });
    } else {
      scheduleAuto();
    }
  }, delay);
}

function closeStream() {
  window.clearTimeout(state.streamRetryTimer);
  state.streamRetryTimer = null;

  if (state.stream) {
    state.stream.close();
    state.stream = null;
  }

  state.streamKey = null;
  state.streamOpen = false;
  state.streamAttempts = 0;
  state.streamRefreshPending = false;
  driveStreamState();
}

function scheduleStreamReconnect(key) {
  if (state.streamRetryTimer) {
    return;
  }

  const exponent = Math.min(Math.max(state.streamAttempts - 1, 0), 3);
  const delay = Math.min(STREAM_RETRY_MAX_MS, STREAM_RETRY_BASE_MS * 2 ** exponent);

  state.streamRetryTimer = window.setTimeout(() => {
    state.streamRetryTimer = null;

    if (!state.lastQuery || queryKey(state.lastQuery) !== key) {
      return;
    }

    connectStream(key, state.lastQuery);
  }, delay);
}

function connectStream(key, query) {
  if (typeof window.EventSource !== "function") {
    return;
  }

  window.clearTimeout(state.streamRetryTimer);
  state.streamRetryTimer = null;
  state.streamKey = key;

  let source;

  try {
    source = new EventSource(`/api/jobs/stream?${buildStreamQueryString(query)}`);
  } catch {
    state.streamAttempts += 1;
    scheduleStreamReconnect(key);
    return;
  }

  state.stream = source;
  state.streamOpen = false;
  driveStreamState();

  source.addEventListener("open", () => {
    if (state.stream !== source) {
      return;
    }

    state.streamAttempts = 0;
    state.streamOpen = true;
    driveStreamState();
  });

  source.addEventListener("snapshot", (event) => {
    if (state.stream !== source || state.streamKey !== key) {
      return;
    }

    let payload = null;

    try {
      payload = JSON.parse(event.data || "null");
    } catch {
      payload = null;
    }

    const serverTime = payload?.fetchedAt ? Date.parse(payload.fetchedAt) : NaN;
    const localTime = state.lastFetchedAt ? state.lastFetchedAt.getTime() : NaN;

    if (Number.isFinite(serverTime)
      && Number.isFinite(localTime)
      && serverTime === localTime) {
      return;
    }

    requestStreamRefresh(key);
  });

  source.addEventListener("error", () => {
    if (state.stream !== source) {
      return;
    }

    source.close();
    state.stream = null;
    state.streamOpen = false;
    state.streamAttempts += 1;
    driveStreamState();

    if (state.lastQuery && queryKey(state.lastQuery) === key) {
      // Resume adaptive polling immediately while the stream reconnects.
      scheduleAuto();
      scheduleStreamReconnect(key);
    }
  });
}

function ensureStream(query) {
  if (!query || typeof window.EventSource !== "function") {
    return;
  }

  const key = queryKey(query);

  if (state.streamKey === key && (state.stream || state.streamRetryTimer)) {
    return;
  }

  if (state.streamKey === key) {
    connectStream(key, query);
    return;
  }

  closeStream();
  connectStream(key, query);
}

function requestStreamRefresh(key) {
  if (!state.lastQuery || queryKey(state.lastQuery) !== key) {
    return;
  }

  if (document.visibilityState !== "visible" || state.controller) {
    state.streamRefreshPending = true;
    return;
  }

  state.streamRefreshPending = false;
  runSearch(state.lastQuery, {
    silent: true,
    trigger: "auto"
  });
}

function scheduleAfterResponse(data) {
  if (data.refreshing && state.refreshFollowUps < MAX_REFRESH_FOLLOW_UPS) {
    state.refreshFollowUps += 1;
    scheduleAuto(REFRESH_FOLLOW_UP_MS);
    return;
  }

  state.refreshFollowUps = 0;
  scheduleAuto(refreshIntervalFor(state.lastQuery));
}

function renderResponse(data, context) {
  const previousIds = state.jobIds;
  const isFirstResult = !state.hasResults;
  const currentKey = queryKey(context.query);
  const queryChanged = state.queryKey !== null && state.queryKey !== currentKey;
  const newIds = new Set();

  if (!isFirstResult && !queryChanged) {
    for (const job of data.jobs) {
      if (!previousIds.has(job.id) && !job.postedAtEstimated) {
        newIds.add(job.id);
      }
    }
  }

  const signature = data.jobs.map((job) => job.id).join("|");
  const listChanged = signature !== state.signature || data.jobs.length === 0;
  const listCleared = elements.jobs.querySelector(".job-card") === null;
  const sheetOpen = Boolean(elements.filterSheet?.open);
  // If the reader is deep in the list, hold incoming jobs behind a pill so the
  // feed doesn't jump under their eyes. Only deferral on quiet auto refreshes.
  const deferRender = !isFirstResult && !queryChanged && newIds.size > 0
    && context.trigger === "auto" && !context.forceRender && !sheetOpen
    && state.hasResults
    && window.scrollY > Math.min(window.innerHeight * 0.6, 520);

  state.hasResults = true;
  state.lastError = false;
  state.freshnessError = false;
  state.lastFetchedAt = new Date(data.fetchedAt);
  state.refreshing = data.refreshing === true;
  state.queryKey = currentKey;
  state.lastQuery = { ...context.query, levels: [...context.query.levels] };

  if (deferRender) {
    state.pendingPayload = { data, context };
    state.pendingNewIds = new Set(newIds);
  } else {
    state.jobIds = new Set(data.jobs.map((job) => job.id));
    state.signature = signature;
    clearPendingNew();
  }

  const speedLabel = state.refreshing
    ? "Osvežavam"
    : data.cached
      ? "Iz keša"
      : context.elapsed < 0.1
        ? "<0,1 s"
        : `${context.elapsed.toFixed(1).replace(".", ",")} s`;

  const jobCount = data.jobs.length;
  state.resultCount = jobCount;
  elements.resultsHead.hidden = false;
  elements.resultsTitle.textContent = data.roleLabel;
  elements.resultsSub.textContent = describeQuery(context.query);
  elements.resultsKicker.textContent = jobCount === 0
    ? "Nema rezultata"
    : `${positionsLabel(jobCount)} · ${speedLabel}`;
  elements.status.textContent = "";
  elements.sourceNote.hidden = true;

  renderSources(data.sources);
  renderSourceNote(data.sources);

  if (jobCount === 0) {
    renderEmpty(data, context.query);
    hideLoadMore();
  } else if (!deferRender && (listChanged || listCleared)) {
    state.visibleJobs = data.jobs;
    state.freshIds = newIds;
    state.renderedCount = Math.min(RENDER_CHUNK, data.jobs.length);
    renderJobs(data.jobs.slice(0, state.renderedCount), newIds);
    updateLoadMore();
  }

  if (state.refreshing) {
    elements.freshness.textContent = "Proveravam nove pozicije…";
  } else {
    updateFreshness();
  }

  updateSheetApplyLabel();

  if (queryChanged && !isFirstResult && !elements.filterSheet?.open) {
    scrollToResults();
  }

  if (deferRender) {
    state.pendingUpdateToast = false;
    elements.newPillLabel.textContent = newPositionsPillLabel(newIds.size);
    elements.newPill.hidden = false;
    announce(`${newPositionsMessage(newIds.size)} Prikaži nove pozicije.`);
  } else if (newIds.size > 0) {
    state.pendingUpdateToast = false;
    const message = newPositionsMessage(newIds.size);
    if (!context.fromPill) {
      showToast(message);
    }
    announce(message);
  } else if (state.pendingUpdateToast && !state.refreshing) {
    // The manual update may have been answered from cache while a background
    // refresh is still running; confirm once that refresh has finished.
    state.pendingUpdateToast = false;
    const message = upToDateMessage(data.jobs.length);
    showToast(message);
    announce(message);
  } else if (context.trigger === "update" && !state.refreshing) {
    const message = upToDateMessage(data.jobs.length);
    showToast(message);
    announce(message);
  } else if (context.trigger === "update") {
    state.pendingUpdateToast = true;
  }

  scheduleAfterResponse(data);
}

function renderError(message) {
  state.hasResults = false;
  state.lastError = true;
  state.freshnessError = true;
  state.jobIds = new Set();
  state.signature = "";
  state.refreshing = false;
  state.resultCount = 0;
  clearPendingNew();
  elements.resultsHead.hidden = false;
  elements.resultsTitle.textContent = roleLabel(state.lastQuery?.role || elements.role.value);
  elements.resultsKicker.textContent = "Pretraga nije uspela";
  elements.sourceChips.replaceChildren();
  elements.sourceNote.hidden = true;
  elements.freshness.textContent = "Nema veze";
  elements.status.textContent = "";

  const wrapper = document.createElement("div");
  wrapper.className = "error-state";

  const icon = document.createElement("div");
  icon.className = "state-icon";
  icon.setAttribute("aria-hidden", "true");
  icon.innerHTML = '<svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round"><path d="M12 7v6" /><circle cx="12" cy="17" r="0.9" fill="currentColor" stroke="none" /></svg>';

  const heading = document.createElement("h3");
  heading.textContent = "Izvori se nisu javili.";

  const text = document.createElement("p");
  text.textContent = message || "Nešto je pošlo po zlu pri proveri sajtova. Pokušaj ponovo za trenutak.";

  const actions = document.createElement("div");
  actions.className = "empty-actions";

  const retry = document.createElement("button");
  retry.type = "button";
  retry.className = "recovery-button";
  retry.textContent = "Pokušaj ponovo";
  retry.addEventListener("click", () => {
    runSearch(readQuery(), { refresh: true, skeletons: true, trigger: "search" });
  });
  actions.append(retry);

  wrapper.append(icon, heading, text, actions);
  hideLoadMore();
  elements.jobs.replaceChildren(wrapper);
  announce("Pretraga nije uspela. Pokušaj ponovo.");
}

class UserFacingError extends Error {}

async function runSearch(query, options = {}) {
  const {
    silent = false,
    refresh = false,
    skeletons = false,
    trigger = "search"
  } = options;
  const requestId = ++state.activeRequest;
  const started = performance.now();
  const key = queryKey(query);

  if (trigger !== "auto"
    || (state.pendingPayload && queryKey(state.pendingPayload.context.query) !== key)) {
    clearPendingNew();
  }

  window.clearTimeout(state.autoTimer);
  state.autoTimer = null;

  if (state.controller) {
    state.controller.abort();
  }

  const controller = new AbortController();
  state.controller = controller;
  state.lastAttemptAt = Date.now();
  state.lastError = false;
  state.loading = true;
  state.silentRequest = silent;
  state.requestTrigger = trigger;

  if (!silent) {
    state.refreshFollowUps = 0;
    state.pendingUpdateToast = false;
  }

  if (!silent) {
    elements.resultsHead.hidden = false;
    elements.resultsTitle.textContent = roleLabel(query.role);
    elements.resultsSub.textContent = describeQuery(query);
    elements.resultsKicker.textContent = trigger === "update"
      ? "Osvežavam rezultate"
      : "Pretražujem sajtove";
    elements.freshness.textContent = trigger === "update"
      ? "Proveravam sajtove…"
      : "Pretražujem upravo…";
    elements.syncLine.classList.remove("is-updating");
    elements.sourceNote.hidden = true;
    elements.status.textContent = "";
    elements.jobs.setAttribute("aria-busy", "true");

    if (skeletons) {
      renderSkeletons();
      renderSourcesLoading();
    }
  } else {
    elements.freshness.textContent = trigger === "filter"
      ? "Primenjujem filtere…"
      : "Proveravam nove pozicije…";
  }

  syncBusyUi();

  try {
    const timeoutSignal = typeof AbortSignal.timeout === "function"
      ? AbortSignal.timeout(REQUEST_TIMEOUT_MS)
      : null;
    const signal = timeoutSignal && typeof AbortSignal.any === "function"
      ? AbortSignal.any([controller.signal, timeoutSignal])
      : controller.signal;
    const headers = { Accept: "application/json" };
    // Conditional polling: when nothing changed the server answers 304 and we
    // keep the cards already on screen instead of downloading the same JSON.
    const canRevalidate = !refresh && state.etag !== null && state.etagKey === key;

    if (canRevalidate) {
      headers["If-None-Match"] = state.etag;
    }

    const response = await fetch(
      `/api/jobs?${buildQueryString(query, refresh)}`,
      {
        signal,
        cache: "no-store",
        headers
      }
    );

    if (response.status === 304) {
      if (requestId !== state.activeRequest) {
        return;
      }

      state.consecutiveErrors = 0;
      state.freshnessError = false;

      if (state.hasResults && !state.refreshing) {
        updateFreshness();
      }

      if (isLiveQuery(query)) {
        ensureStream(query);
      }

      // A manual refresh waiting on a background rebuild still gets its 2s
      // follow-ups; otherwise a 304 would push the next poll out to a minute.
      if (state.refreshing && state.refreshFollowUps < MAX_REFRESH_FOLLOW_UPS) {
        state.refreshFollowUps += 1;
        scheduleAuto(REFRESH_FOLLOW_UP_MS);
      } else {
        state.refreshFollowUps = 0;
        scheduleAuto(refreshIntervalFor(query));
      }

      return;
    }

    const data = await response.json().catch(() => null);

    if (!response.ok) {
      throw new UserFacingError(data?.error || `Pretraga je vratila grešku ${response.status}.`);
    }

    if (!data || !Array.isArray(data.jobs)) {
      throw new UserFacingError("Server je vratio neočekivan odgovor. Pokušaj ponovo.");
    }

    if (requestId !== state.activeRequest) {
      return;
    }

    state.consecutiveErrors = 0;
    state.etag = response.headers.get("ETag");
    state.etagKey = state.etag ? key : null;

    renderResponse(data, {
      elapsed: (performance.now() - started) / 1000,
      query,
      trigger,
      silent
    });

    // The live lane keeps a push channel open; the server rebuilds its
    // snapshot while connected, so the 15s poll becomes only a fallback.
    if (isLiveQuery(query)) {
      ensureStream(query);
    } else {
      closeStream();
    }

    driveStreamState();

    if (!silent) {
      rememberQuery(query);
    }
  } catch (error) {
    if (error.name === "AbortError") {
      return;
    }

    if (requestId !== state.activeRequest) {
      return;
    }

    state.consecutiveErrors += 1;

    // Never show raw browser messages (e.g. "Failed to fetch") in this
    // Serbian-only UI; only errors we created carry user-facing text.
    const message = error instanceof UserFacingError
      ? error.message
      : error?.name === "TimeoutError"
        ? "Pretraga traje predugo. Proveri vezu i pokušaj ponovo."
        : "Nema veze sa serverom. Proveri internet vezu i pokušaj ponovo.";

    if (silent && state.hasResults) {
      state.pendingUpdateToast = false;
      state.freshnessError = true;
      elements.freshness.textContent = "Provera uživo nije uspela — pokušavam ponovo";
      showToast(`Provera uživo nije uspela. Pokušavam ponovo za ${retryDelayLabel(query)}.`, "error");
      scheduleAuto();
    } else if (trigger === "update" && state.hasResults) {
      state.pendingUpdateToast = false;
      state.freshnessError = true;
      elements.freshness.textContent = "Osvežavanje nije uspelo — prikazujem prethodne rezultate";
      showToast("Nije moguće preuzeti nove rezultate. Prikazujem poslednje stanje.", "error");
      announce("Osvežavanje nije uspelo. Prikazujem prethodne rezultate.");
      scheduleAuto();
    } else {
      state.pendingUpdateToast = false;
      renderError(message);
    }
  } finally {
    if (requestId === state.activeRequest) {
      state.loading = false;
      state.silentRequest = false;
      state.requestTrigger = "search";
      state.controller = null;
      elements.jobs.setAttribute("aria-busy", "false");
      syncBusyUi();

      if (state.hasResults && !state.refreshing) {
        updateFreshness();
      }

      // An SSE event landed while this request was in flight. Fetch once more
      // shortly so the newest snapshot is picked up without a tight loop.
      if (state.streamRefreshPending) {
        state.streamRefreshPending = false;
        scheduleAuto(500);
      }
    }
  }
}

function driveTheme() {
  const theme = document.documentElement.dataset.theme === "dark" ? "dark" : "light";
  const action = theme === "dark" ? "Prebaci na svetli režim" : "Prebaci na tamni režim";

  elements.themeToggle.setAttribute("aria-label", action);
  elements.themeToggle.title = action;
  elements.themeColor.setAttribute("content", THEME_COLORS[theme]);
}

function setTheme(theme, persist) {
  const next = theme === "dark" ? "dark" : "light";
  document.documentElement.dataset.theme = next;
  driveTheme();

  if (persist) {
    try {
      window.localStorage.setItem("sjf-theme", next);
    } catch {
      // Theme still applies for this visit.
    }
  }
}

function hasStoredTheme() {
  try {
    const value = window.localStorage.getItem("sjf-theme");
    return value === "light" || value === "dark";
  } catch {
    return false;
  }
}

async function loadRoles() {
  try {
    const response = await fetch("/api/roles", { cache: "no-store" });

    if (!response.ok) {
      throw new Error("Nije moguće učitati uloge.");
    }

    state.roles = await response.json();
  } catch {
    state.roles = fallbackRoles.map(([id, label]) => ({ id, label }));
  }

  elements.role.replaceChildren(
    ...state.roles.map((role) => {
      const option = document.createElement("option");
      option.value = role.id;
      option.textContent = role.label;
      return option;
    })
  );

  return state.roles;
}

function openFilterSheet() {
  if (!elements.filterSheet
    || typeof elements.filterSheet.showModal !== "function"
    || elements.filterSheet.open) {
    return;
  }

  state.sheetDirty = false;
  elements.filterSheetSlot.append(elements.form, elements.finderFoot);
  elements.filterToggle.setAttribute("aria-expanded", "true");
  updateSheetApplyLabel();
  elements.filterSheet.showModal();
}

function closeFilterSheet() {
  if (elements.filterSheet?.open) {
    elements.filterSheet.close();
  }
}

elements.filterSheet?.addEventListener("close", () => {
  elements.filterToggle.setAttribute("aria-expanded", "false");
  // Return the same form nodes so all listeners and filter state survive.
  elements.rail.insertBefore(elements.form, elements.progress);
  elements.rail.insertBefore(elements.finderFoot, elements.progress);

  if (state.sheetDirty || queryKey(readQuery()) !== state.queryKey) {
    state.sheetDirty = false;
    window.setTimeout(scrollToResults, 0);
  } else {
    state.sheetDirty = false;
  }
});

elements.filterSheet?.addEventListener("click", (event) => {
  if (event.target === elements.filterSheet) {
    closeFilterSheet();
  }
});

elements.filterToggle?.addEventListener("click", openFilterSheet);
elements.filterSheetClose?.addEventListener("click", closeFilterSheet);
elements.filterSheetApply?.addEventListener("click", closeFilterSheet);

elements.newPill?.addEventListener("click", () => {
  const pending = state.pendingPayload;

  if (!pending) {
    clearPendingNew();
    return;
  }

  clearPendingNew();
  renderResponse(pending.data, {
    ...pending.context,
    forceRender: true,
    fromPill: true,
    trigger: "pill"
  });

  scrollToResults();
});

elements.form.addEventListener("submit", (event) => {
  event.preventDefault();
  window.clearTimeout(state.filterTimer);
  state.filterTimer = null;
  runSearch(readQuery(), {
    refresh: true,
    skeletons: true,
    trigger: "search"
  });

  if (elements.filterSheet?.open) {
    elements.filterSheet.close();
  }
});

elements.updateButton.addEventListener("click", () => {
  window.clearTimeout(state.filterTimer);
  state.filterTimer = null;
  runSearch(readQuery(), {
    refresh: true,
    skeletons: false,
    trigger: "update"
  });
});

elements.loadMore.addEventListener("click", () => {
  const start = state.renderedCount;
  const end = Math.min(start + RENDER_CHUNK, state.visibleJobs.length);

  if (start >= end) {
    updateLoadMore();
    return;
  }

  appendJobs(state.visibleJobs.slice(start, end), state.freshIds);
  state.renderedCount = end;
  updateLoadMore();
});

elements.role.addEventListener("change", scheduleFilterSearch);
elements.location.addEventListener("change", scheduleFilterSearch);
elements.work.addEventListener("change", scheduleFilterSearch);
elements.sort.addEventListener("change", scheduleFilterSearch);

elements.levelAll.addEventListener("change", () => {
  if (elements.levelAll.checked) {
    elements.levelInputs.forEach((input) => {
      input.checked = false;
    });
  } else if (!elements.levelInputs.some((input) => input.checked)) {
    // Never allow the empty state: an unchecked "Svi nivoi" falls back to all.
    elements.levelAll.checked = true;
  }

  scheduleFilterSearch();
});

elements.levelInputs.forEach((input) => {
  input.addEventListener("change", () => {
    const checked = elements.levelInputs.filter((item) => item.checked);
    const allSelected = checked.length === 0 || checked.length === elements.levelInputs.length;

    elements.levelAll.checked = allSelected;

    if (allSelected) {
      // Choosing every level is the same as no level filter; show "Svi nivoi".
      elements.levelInputs.forEach((item) => {
        item.checked = false;
      });
    }

    scheduleFilterSearch();
  });
});

elements.dayInputs.forEach((input) => {
  input.addEventListener("change", () => {
    // "Danas" is a live view: default it to chronological order so a fresh
    // remote post is not hidden under older local listings. The user can
    // still switch back to "Lokalno prvo" afterwards.
    if (input.checked && Number(input.value) === 0 && elements.sort.value === "local") {
      elements.sort.value = "newest";
    }

    scheduleFilterSearch();
  });
});

elements.themeToggle.addEventListener("click", () => {
  setTheme(
    document.documentElement.dataset.theme === "dark" ? "light" : "dark",
    true
  );
});

document.addEventListener("visibilitychange", () => {
  if (document.visibilityState !== "visible"
    || !state.hasResults
    || !state.lastQuery) {
    return;
  }

  if (isLiveQuery(state.lastQuery)) {
    ensureStream(state.lastQuery);
  }

  if (state.streamRefreshPending) {
    state.streamRefreshPending = false;
    runSearch(state.lastQuery, { silent: true, trigger: "auto" });
    return;
  }

  if (!state.controller && Date.now() - state.lastAttemptAt > refreshIntervalFor(state.lastQuery)) {
    runSearch(state.lastQuery, {
      silent: true,
      trigger: "auto"
    });
  }
});

if (window.matchMedia) {
  const mobileDesk = window.matchMedia("(max-width: 900px)");
  const onDeskChange = (event) => {
    if (!event.matches && elements.filterSheet?.open) {
      closeFilterSheet();
    }
  };

  if (mobileDesk.addEventListener) {
    mobileDesk.addEventListener("change", onDeskChange);
  } else if (mobileDesk.addListener) {
    mobileDesk.addListener(onDeskChange);
  }

  const colorScheme = window.matchMedia("(prefers-color-scheme: dark)");

  if (colorScheme.addEventListener) {
    colorScheme.addEventListener("change", (event) => {
      if (!hasStoredTheme()) {
        setTheme(event.matches ? "dark" : "light", false);
      }
    });
  }
}

window.setInterval(updateFreshness, 1_000);

driveTheme();
elements.dateline.textContent = formatDateline();
driveStreamState();

loadRoles().then(() => {
  applyPreferences(initialPreferences());
  updateFilterToggle();
  updateSheetApplyLabel();
  const query = readQuery();
  runSearch(query, { skeletons: true, trigger: "search" });
});
