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
    },

    lockBodyScroll: function () {
        document.body.style.overflow = 'hidden';
        document.body.style.position = 'fixed';
        document.body.style.width = '100%';
        document.body.style.height = '100%';
    },

    unlockBodyScroll: function () {
        document.body.style.overflow = '';
        document.body.style.position = '';
        document.body.style.width = '';
        document.body.style.height = '';
    }
};
