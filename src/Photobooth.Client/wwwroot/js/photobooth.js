// Photobooth JavaScript interop functions

window.photobooth = {
    toggleFullscreen: function () {
        if (!document.fullscreenElement) {
            document.documentElement.requestFullscreen().catch(err => {
                console.warn('Fullscreen request failed:', err);
            });
            return true;
        } else {
            document.exitFullscreen();
            return false;
        }
    },

    isFullscreen: function () {
        return !!document.fullscreenElement;
    }
};
