(() => {
    const formatRemaining = (ms) => {
        const totalSeconds = Math.max(0, Math.floor(ms / 1000));
        const hours = Math.floor(totalSeconds / 3600);
        const minutes = Math.floor((totalSeconds % 3600) / 60);
        const seconds = totalSeconds % 60;
        return `${hours}:${String(minutes).padStart(2, "0")}:${String(seconds).padStart(2, "0")}`;
    };

    const tick = (countdown, resetAt) => {
        const remaining = resetAt.getTime() - Date.now();
        countdown.textContent = formatRemaining(remaining);
    };

    const start = () => {
        document.querySelectorAll("[data-cpu-day-meter]").forEach((meter) => {
            const countdown = meter.querySelector("[data-cpu-day-countdown]");
            const resetAtValue = meter.dataset.resetAt;
            if (!countdown || !resetAtValue) {
                return;
            }

            const resetAt = new Date(resetAtValue);
            if (Number.isNaN(resetAt.getTime())) {
                return;
            }

            tick(countdown, resetAt);
            window.setInterval(() => tick(countdown, resetAt), 1000);
        });
    };

    if (document.readyState === "loading") {
        document.addEventListener("DOMContentLoaded", start);
    } else {
        start();
    }
})();
