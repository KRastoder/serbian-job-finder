const AUTO_REFRESH_MS = 60_000;
const REFRESH_FOLLOW_UP_MS = 2_000;
const MAX_REFRESH_FOLLOW_UPS = 6;
const ALL_LEVELS = ["intern", "junior", "medior", "senior"];
const DAY_OPTIONS = [1, 7, 14, 30, 365];

const LEVEL_LABELS = {
  intern: "Intern",
  junior: "Junior",
  medior: "Medior",
  senior: "Senior"
};

const DAY_LABELS = {
  1: "the last 24 hours",
  7: "the last week",
  14: "the last 2 weeks",
  30: "the last month",
  365: "the last year"
};

const SOURCES = [
  ["helloworld", "HelloWorld"],
  ["infostud", "Infostud"],
  ["joberty", "Joberty"],
  ["linkedin", "LinkedIn"],
  ["jooble", "Jooble"],
  ["wwr", "We Work Remotely"],
  ["remoteok", "Remote OK"],
  ["jobicy", "Jobicy"],
  ["mojposao", "MojPosao"],
  ["bumeran", "Bumeran"],
  ["jobar", "Jobar"],
  ["poslovinfo", "PosloviInfo"]
];

const THEME_COLORS = {
  light: "#f2f0eb",
  dark: "#0f0e0d"
};

const state = {
  roles: [],
  controller: null,
  activeRequest: 0,
  lastQuery: null,
  queryKey: null,
  signature: "",
  jobIds: new Set(),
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
  autoTimer: null,
  toastTimer: null
};

const elements = {
  card: document.querySelector(".finder"),
  form: document.querySelector("#search-form"),
  role: document.querySelector("#role"),
  levelInputs: [...document.querySelectorAll('input[name="level"]')],
  dayInputs: [...document.querySelectorAll('input[name="days"]')],
  button: document.querySelector("#search-button"),
  buttonLabel: document.querySelector(".search-button-label"),
  searchState: document.querySelector("#search-state"),
  progress: document.querySelector("#progress"),
  resultsHead: document.querySelector("#results-head"),
  resultsKicker: document.querySelector("#results-kicker"),
  resultsTitle: document.querySelector("#results-heading"),
  resultsSub: document.querySelector("#results-sub"),
  sourceChips: document.querySelector("#source-chips"),
  sourceNote: document.querySelector("#source-note"),
  status: document.querySelector("#status"),
  jobs: document.querySelector("#jobs"),
  freshness: document.querySelector("#freshness"),
  syncLine: document.querySelector(".sync-line"),
  updateButton: document.querySelector("#update-button"),
  updateButtonLabel: document.querySelector(".update-button-label"),
  toast: document.querySelector("#toast"),
  srStatus: document.querySelector("#sr-status"),
  themeToggle: document.querySelector("#theme-toggle"),
  themeColor: document.querySelector("#theme-color"),
  jobTemplate: document.querySelector("#job-template"),
  skeletonTemplate: document.querySelector("#skeleton-template")
};

const fallbackRoles = [
  ["all", "All IT jobs"],
  ["full-stack", "Full Stack Developer"],
  ["frontend", "Frontend Developer"],
  ["backend", "Backend Developer"],
  ["mobile", "Mobile Developer"],
  ["devops", "DevOps / SRE"],
  ["qa", "QA / Testing"],
  ["data", "Data / AI / ML"],
  ["security", "Security"],
  ["design", "UX / UI Design"],
  ["product", "Product / Project Management"]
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

function storedPreferences() {
  try {
    return {
      role: window.localStorage.getItem("sjf-role"),
      levels: window.localStorage.getItem("sjf-levels"),
      days: Number(window.localStorage.getItem("sjf-days"))
    };
  } catch {
    return {};
  }
}

function initialPreferences() {
  const params = new URLSearchParams(window.location.search);
  const stored = storedPreferences();
  const dayValue = Number(params.get("days") || stored.days);
  const levelValue = params.has("levels") ? params.get("levels") : stored.levels;

  return {
    role: params.get("role") || stored.role || "all",
    levels: normalizeLevels(levelValue),
    days: DAY_OPTIONS.includes(dayValue) ? dayValue : 30
  };
}

function applyPreferences(preferences) {
  const role = state.roles.some((item) => item.id === preferences.role)
    ? preferences.role
    : "all";
  elements.role.value = role;

  const selectedLevels = new Set(preferences.levels);
  elements.levelInputs.forEach((input) => {
    input.checked = selectedLevels.size === 0 || selectedLevels.has(input.value);
  });

  const days = DAY_OPTIONS.includes(preferences.days) ? preferences.days : 30;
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
    levels,
    days: checkedDays ? Number(checkedDays.value) : 30
  };
}

function queryKey(query) {
  return `${query.role}|${query.days}|${query.levels.join(",")}`;
}

function buildQueryString(query, refresh) {
  const params = new URLSearchParams({
    role: query.role,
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

function rememberQuery(query) {
  try {
    window.localStorage.setItem("sjf-role", query.role);
    window.localStorage.setItem("sjf-days", String(query.days));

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

  if (query.levels.length > 0) {
    url.searchParams.set("levels", query.levels.join(","));
  } else {
    url.searchParams.delete("levels");
  }

  window.history.replaceState(null, "", url);
}

function roleLabel(role) {
  return state.roles.find((item) => item.id === role)?.label || "IT jobs";
}

function describeQuery(query) {
  const levels = query.levels.length === 0
    ? "All levels"
    : query.levels.map((level) => LEVEL_LABELS[level]).join(" · ");
  const windowLabel = DAY_LABELS[query.days] || DAY_LABELS[30];

  return `${levels} · posted in ${windowLabel}`;
}

function formatPosted(value) {
  if (!value) {
    return "Recently";
  }

  const date = new Date(value);

  if (Number.isNaN(date.getTime())) {
    return "Recently";
  }

  const startOfDay = (input) => new Date(input.getFullYear(), input.getMonth(), input.getDate());
  const days = Math.round((startOfDay(new Date()) - startOfDay(date)) / 86_400_000);

  if (days <= 0) {
    return "Today";
  }

  if (days === 1) {
    return "Yesterday";
  }

  if (days < 7) {
    return `${days}d ago`;
  }

  if (days < 30) {
    return `${Math.floor(days / 7)}w ago`;
  }

  const options = { day: "numeric", month: "short" };

  if (date.getFullYear() !== new Date().getFullYear()) {
    options.year = "numeric";
  }

  return date.toLocaleDateString("en-GB", options);
}

function formatExactDate(value) {
  if (!value) {
    return "";
  }

  const date = new Date(value);

  if (Number.isNaN(date.getTime())) {
    return "";
  }

  return date.toLocaleDateString("en-GB", {
    day: "numeric",
    month: "short",
    year: "numeric"
  });
}

function formatDeadline(value) {
  if (!value) {
    return null;
  }

  const date = new Date(value);

  if (Number.isNaN(date.getTime()) || date < new Date()) {
    return null;
  }

  return `Apply by ${date.toLocaleDateString("en-GB", { day: "numeric", month: "short" })}`;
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
  elements.buttonLabel.textContent = searchBusy ? "Scanning boards…" : "Find me a job!";
  elements.updateButton.classList.toggle("is-busy", updateBusy);
  elements.updateButton.disabled = lockControls || !state.hasResults;
  elements.updateButtonLabel.textContent = updateBusy ? "Updating…" : "Update";
  elements.role.disabled = lockControls;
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
      ? "Checking for new roles…"
      : updateBusy
        ? "Fetching the newest roles…"
        : "Scanning the boards…"
    : state.lastError
      ? "Search failed"
      : state.freshnessError
        ? "Showing the last snapshot"
        : state.hasResults
          ? "Live results"
          : "Ready when you are";
}

function renderSkeletons(count = 4) {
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
      count.textContent = !source.enabled ? "off" : source.ok ? String(source.count) : "!";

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
  heading.textContent = "No matches right now.";

  const failed = data.sources.filter((source) => source.enabled && !source.ok);
  const roleText = query.role === "all" ? "IT" : roleLabel(query.role).toLowerCase();
  const levelText = query.levels.length === 0
    ? ""
    : ` at ${query.levels.map((level) => LEVEL_LABELS[level]).join(" / ")} level`;
  const windowLabel = DAY_LABELS[query.days] || DAY_LABELS[30];

  const text = document.createElement("p");
  text.textContent = `No ${roleText} roles${levelText} were posted in ${windowLabel}. Try a wider date range or more levels.${failed.length > 0 ? " One of the boards could not be reached." : ""}`;

  wrapper.append(icon, heading, text);
  elements.jobs.replaceChildren(wrapper);
}

function createJob(job, index, freshIds) {
  const card = elements.jobTemplate.content.firstElementChild.cloneNode(true);
  const fresh = freshIds.has(job.id);
  const level = ALL_LEVELS.includes(job.seniority) ? job.seniority : "medior";

  card.dataset.id = job.id;
  card.style.animationDelay = `${Math.min(index * 14, 180)}ms`;

  if (fresh) {
    card.classList.add("is-fresh");
  }

  const avatar = card.querySelector(".job-avatar");
  avatar.textContent = companyInitials(job.company);

  const titleLink = card.querySelector(".job-title a");
  titleLink.href = job.url;
  titleLink.textContent = job.title;
  titleLink.setAttribute("aria-label", `${job.title} at ${job.company} (opens in a new tab)`);

  card.querySelector(".job-company strong").textContent = job.company || "Company not listed";

  const details = [...new Set([job.location, job.workMode].filter(Boolean))];
  card.querySelector(".job-location").textContent = details.join(" · ");

  const posted = card.querySelector(".job-posted");

  if (job.postedAt) {
    posted.dateTime = job.postedAt;
    posted.title = `Posted ${formatExactDate(job.postedAt)}`;
    posted.textContent = formatPosted(job.postedAt);
  } else {
    posted.textContent = "Recently";
  }

  if (fresh) {
    const newBadge = card.querySelector(".new-badge");
    newBadge.classList.add("is-visible");
    newBadge.title = "Added since your last check";
  }

  const levelBadge = card.querySelector(".level-badge");
  levelBadge.dataset.level = level;
  levelBadge.textContent = LEVEL_LABELS[level] || "Medior";
  levelBadge.title = "Level estimated from the job title";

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
    deadlineElement.hidden = false;
  }

  const apply = card.querySelector(".job-apply");
  apply.href = job.url;
  apply.setAttribute("aria-label", `Apply for ${job.title} at ${job.company} (opens in a new tab)`);

  return card;
}

function renderJobs(jobs, freshIds) {
  const fragment = document.createDocumentFragment();

  jobs.forEach((job, index) => {
    fragment.append(createJob(job, index, freshIds));
  });

  elements.jobs.replaceChildren(fragment);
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
    elements.freshness.textContent = "Synced just now";
  } else if (seconds < 60) {
    elements.freshness.textContent = `Synced ${seconds}s ago`;
  } else if (seconds < 3_600) {
    elements.freshness.textContent = `Synced ${Math.floor(seconds / 60)}m ago`;
  } else {
    elements.freshness.textContent = "Synced over an hour ago";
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

function scheduleAuto(delay = AUTO_REFRESH_MS) {
  window.clearTimeout(state.autoTimer);
  state.autoTimer = null;

  if (!state.hasResults) {
    return;
  }

  state.autoTimer = window.setTimeout(() => {
    if (document.visibilityState === "visible" && state.lastQuery) {
      runSearch(state.lastQuery, { silent: true, trigger: "auto" });
    } else {
      scheduleAuto();
    }
  }, delay);
}

function scheduleAfterResponse(data) {
  if (data.refreshing && state.refreshFollowUps < MAX_REFRESH_FOLLOW_UPS) {
    state.refreshFollowUps += 1;
    scheduleAuto(REFRESH_FOLLOW_UP_MS);
    return;
  }

  state.refreshFollowUps = 0;
  scheduleAuto(AUTO_REFRESH_MS);
}

function renderResponse(data, context) {
  const previousIds = state.jobIds;
  const isFirstResult = !state.hasResults;
  const currentKey = queryKey(context.query);
  const queryChanged = state.queryKey !== null && state.queryKey !== currentKey;
  const newIds = new Set();

  if (!isFirstResult && !queryChanged) {
    for (const job of data.jobs) {
      if (!previousIds.has(job.id)) {
        newIds.add(job.id);
      }
    }
  }

  const signature = data.jobs.map((job) => job.id).join("|");
  const listChanged = signature !== state.signature || data.jobs.length === 0;
  const listCleared = elements.jobs.querySelector(".job-card") === null;

  state.hasResults = true;
  state.lastError = false;
  state.freshnessError = false;
  state.lastFetchedAt = new Date(data.fetchedAt);
  state.refreshing = data.refreshing === true;
  state.jobIds = new Set(data.jobs.map((job) => job.id));
  state.signature = signature;
  state.queryKey = currentKey;
  state.lastQuery = { ...context.query, levels: [...context.query.levels] };

  const speedLabel = state.refreshing
    ? "Updating"
    : data.cached
      ? "Instant"
      : context.elapsed < 0.1
        ? "<0.1s"
        : `${context.elapsed.toFixed(1)}s`;

  const jobCount = data.jobs.length;
  elements.resultsHead.hidden = false;
  elements.resultsTitle.textContent = data.roleLabel;
  elements.resultsSub.textContent = describeQuery(context.query);
  elements.resultsKicker.textContent = jobCount === 0
    ? "No matches"
    : `${jobCount} ${jobCount === 1 ? "role" : "roles"} · ${speedLabel}`;
  elements.status.textContent = "";
  elements.sourceNote.hidden = true;

  renderSources(data.sources);
  renderSourceNote(data.sources);

  if (jobCount === 0) {
    renderEmpty(data, context.query);
  } else if (listChanged || listCleared) {
    renderJobs(data.jobs, newIds);
  }

  if (state.refreshing) {
    elements.freshness.textContent = "Checking for new roles…";
  } else {
    updateFreshness();
  }

  if (newIds.size > 0) {
    state.pendingUpdateToast = false;
    const message = `${newIds.size} new ${newIds.size === 1 ? "job" : "jobs"} just appeared.`;
    showToast(message);
    announce(message);
  } else if (state.pendingUpdateToast && !state.refreshing) {
    // The manual update may have been answered from cache while a background
    // refresh is still running; confirm once that refresh has finished.
    state.pendingUpdateToast = false;
    const message = `You're up to date — ${data.jobs.length} ${data.jobs.length === 1 ? "role" : "roles"} checked.`;
    showToast(message);
    announce(message);
  } else if (context.trigger === "update" && !state.refreshing) {
    const message = `You're up to date — ${data.jobs.length} ${data.jobs.length === 1 ? "role" : "roles"} checked.`;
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
  elements.resultsHead.hidden = false;
  elements.resultsTitle.textContent = roleLabel(state.lastQuery?.role || elements.role.value);
  elements.resultsKicker.textContent = "Search failed";
  elements.sourceChips.replaceChildren();
  elements.sourceNote.hidden = true;
  elements.freshness.textContent = "No connection";
  elements.status.textContent = "";

  const wrapper = document.createElement("div");
  wrapper.className = "error-state";

  const icon = document.createElement("div");
  icon.className = "state-icon";
  icon.setAttribute("aria-hidden", "true");
  icon.innerHTML = '<svg viewBox="0 0 24 24" width="22" height="22" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round"><path d="M12 7v6" /><circle cx="12" cy="17" r="0.9" fill="currentColor" stroke="none" /></svg>';

  const heading = document.createElement("h3");
  heading.textContent = "That search did not go through.";

  const text = document.createElement("p");
  text.textContent = message || "Something went wrong while checking the job boards. Try again in a moment.";

  wrapper.append(icon, heading, text);
  elements.jobs.replaceChildren(wrapper);
  announce("Search failed. Try again.");
}

async function runSearch(query, options = {}) {
  const {
    silent = false,
    refresh = false,
    skeletons = false,
    trigger = "search"
  } = options;
  const requestId = ++state.activeRequest;
  const started = performance.now();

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
      ? "Updating results"
      : "Searching the boards";
    elements.freshness.textContent = trigger === "update"
      ? "Checking the boards…"
      : "Scanning now…";
    elements.syncLine.classList.remove("is-updating");
    elements.sourceNote.hidden = true;
    elements.status.textContent = "";
    elements.jobs.setAttribute("aria-busy", "true");

    if (skeletons) {
      renderSkeletons();
      renderSourcesLoading();
    }
  } else {
    elements.freshness.textContent = "Checking for updates…";
  }

  syncBusyUi();

  try {
    const response = await fetch(
      `/api/jobs?${buildQueryString(query, refresh)}`,
      {
        signal: controller.signal,
        cache: "no-store",
        headers: { Accept: "application/json" }
      }
    );

    const data = await response.json().catch(() => null);

    if (!response.ok) {
      throw new Error(data?.error || `The job search returned ${response.status}.`);
    }

    if (requestId !== state.activeRequest) {
      return;
    }

    renderResponse(data, {
      elapsed: (performance.now() - started) / 1000,
      query,
      trigger,
      silent
    });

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

    if (silent && state.hasResults) {
      state.pendingUpdateToast = false;
      state.freshnessError = true;
      elements.freshness.textContent = "Live update failed — retrying";
      showToast("Live update failed. Retrying in a minute.", "error");
      scheduleAuto(AUTO_REFRESH_MS);
    } else if (trigger === "update" && state.hasResults) {
      state.pendingUpdateToast = false;
      state.freshnessError = true;
      elements.freshness.textContent = "Update failed — showing previous results";
      showToast("Could not fetch new results. Showing the last snapshot.", "error");
      announce("Update failed. Showing previous results.");
      scheduleAuto(AUTO_REFRESH_MS);
    } else {
      state.pendingUpdateToast = false;
      renderError(error.message);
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
    }
  }
}

function driveTheme() {
  const theme = document.documentElement.dataset.theme === "dark" ? "dark" : "light";
  const action = theme === "dark" ? "Switch to light appearance" : "Switch to dark appearance";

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
      throw new Error("Could not load roles.");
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

elements.form.addEventListener("submit", (event) => {
  event.preventDefault();
  runSearch(readQuery(), {
    refresh: true,
    skeletons: true,
    trigger: "search"
  });
});

elements.updateButton.addEventListener("click", () => {
  runSearch(readQuery(), {
    refresh: true,
    skeletons: false,
    trigger: "update"
  });
});

elements.role.addEventListener("change", () => {
  rememberQuery(readQuery());
});

elements.levelInputs.forEach((input) => {
  input.addEventListener("change", () => {
    if (!elements.levelInputs.some((item) => item.checked)) {
      elements.levelInputs.forEach((item) => {
        item.checked = true;
      });
    }

    rememberQuery(readQuery());
  });
});

elements.dayInputs.forEach((input) => {
  input.addEventListener("change", () => {
    rememberQuery(readQuery());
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

  if (!state.controller && Date.now() - state.lastAttemptAt > AUTO_REFRESH_MS) {
    runSearch(state.lastQuery, { silent: true, trigger: "auto" });
  }
});

if (window.matchMedia) {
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

loadRoles().then(() => {
  applyPreferences(initialPreferences());
  const query = readQuery();
  runSearch(query, { skeletons: true, trigger: "search" });
});
