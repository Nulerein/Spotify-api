const landingView = document.querySelector("#landing-view");
const dashboardView = document.querySelector("#dashboard-view");
const disconnectButton = document.querySelector("#disconnect-button");
const welcomeCopy = document.querySelector("#welcome-copy");
const trackList = document.querySelector("#track-list");
const loadingState = document.querySelector("#loading-state");
const emptyState = document.querySelector("#empty-state");
const errorState = document.querySelector("#error-state");
const errorMessage = document.querySelector("#error-message");
const rangeLabel = document.querySelector("#range-label");
const trackCount = document.querySelector("#track-count");
const toast = document.querySelector("#toast");
const rangeButtons = [...document.querySelectorAll(".range-tab")];

const ranges = {
  short_term: "LAST 4 WEEKS",
  medium_term: "LAST 6 MONTHS",
  long_term: "ALL TIME"
};

let activeRange = "medium_term";
let toastTimeout;

function showToast(message) {
  toast.textContent = message;
  toast.classList.remove("hidden");
  window.clearTimeout(toastTimeout);
  toastTimeout = window.setTimeout(() => toast.classList.add("hidden"), 5000);
}

function showLanding() {
  landingView.classList.remove("hidden");
  dashboardView.classList.add("hidden");
  disconnectButton.classList.add("hidden");
}

function showDashboard(account) {
  landingView.classList.add("hidden");
  dashboardView.classList.remove("hidden");
  disconnectButton.classList.remove("hidden");
  welcomeCopy.textContent = account.displayName
    ? `Welcome back, ${account.displayName}. Your most-played tracks, gathered in one place.`
    : "Your most-played tracks, gathered in one place.";
}

function formatDuration(durationMs) {
  const seconds = Math.floor((durationMs || 0) / 1000);
  return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, "0")}`;
}

function makeTrackRow(track) {
  const row = document.createElement("article");
  row.className = "track-row";

  const rank = document.createElement("span");
  rank.className = "track-rank";
  rank.textContent = String(track.rank).padStart(2, "0");

  const cover = document.createElement(track.albumImageUrl ? "img" : "span");
  cover.className = track.albumImageUrl ? "track-cover" : "track-cover track-cover-placeholder";
  if (track.albumImageUrl) {
    cover.src = track.albumImageUrl;
    cover.alt = `Cover for ${track.albumName || track.name}`;
    cover.loading = "lazy";
    cover.referrerPolicy = "no-referrer";
  } else {
    cover.textContent = "♪";
    cover.setAttribute("aria-hidden", "true");
  }

  const info = document.createElement("div");
  info.className = "track-info";
  const title = document.createElement("a");
  title.className = "track-name";
  title.textContent = track.name;
  if (track.spotifyUrl) {
    title.href = track.spotifyUrl;
    title.target = "_blank";
    title.rel = "noopener noreferrer";
  }
  const artists = document.createElement("div");
  artists.className = "track-artists";
  artists.textContent = track.artists || "Unknown artist";
  info.append(title, artists);

  const album = document.createElement("span");
  album.className = "track-album";
  album.textContent = track.albumName || formatDuration(track.durationMs);

  row.append(rank, cover, info, album);
  return row;
}

async function loadTracks(timeRange = activeRange) {
  activeRange = timeRange;
  trackList.replaceChildren();
  emptyState.classList.add("hidden");
  errorState.classList.add("hidden");
  loadingState.classList.remove("hidden");
  rangeLabel.textContent = ranges[timeRange];
  rangeButtons.forEach(button => {
    const isActive = button.dataset.range === timeRange;
    button.classList.toggle("active", isActive);
    button.setAttribute("aria-selected", String(isActive));
  });

  try {
    const response = await fetch(`/api/top-tracks?timeRange=${encodeURIComponent(timeRange)}`);
    if (response.status === 401) {
      window.location.assign("/auth/login");
      return;
    }
    if (!response.ok) {
      throw new Error("We couldn't load your tracks. Please try again.");
    }

    const result = await response.json();
    loadingState.classList.add("hidden");
    trackCount.textContent = `${result.items.length} TRACKS`;

    if (result.items.length === 0) {
      emptyState.classList.remove("hidden");
      return;
    }

    const fragment = document.createDocumentFragment();
    result.items.forEach(track => fragment.append(makeTrackRow(track)));
    trackList.append(fragment);
  } catch (error) {
    loadingState.classList.add("hidden");
    errorMessage.textContent = error.message || "We couldn't load your tracks.";
    errorState.classList.remove("hidden");
  }
}

async function initialize() {
  const query = new URLSearchParams(window.location.search);
  if (query.has("authError")) {
    showToast("Spotify sign-in wasn't completed. Please try again.");
    window.history.replaceState({}, "", "/");
  }

  try {
    const response = await fetch("/api/account");
    if (response.status === 401) {
      showLanding();
      return;
    }
    if (!response.ok) {
      throw new Error("We couldn't open your listening space.");
    }

    const account = await response.json();
    showDashboard(account);
    await loadTracks();
  } catch (error) {
    showLanding();
    showToast(error.message || "Something went wrong.");
  }
}

rangeButtons.forEach(button => {
  button.addEventListener("click", () => loadTracks(button.dataset.range));
});

document.querySelector("#retry-button").addEventListener("click", () => loadTracks());
disconnectButton.addEventListener("click", async () => {
  disconnectButton.disabled = true;
  try {
    const response = await fetch("/auth/logout", { method: "POST" });
    if (!response.ok) {
      throw new Error("We couldn't clear your Rhythmory session.");
    }

    window.location.assign("https://www.spotify.com/account/apps/");
  } catch (error) {
    disconnectButton.disabled = false;
    showToast(error.message || "We couldn't clear your Rhythmory session.");
  }
});

initialize();
