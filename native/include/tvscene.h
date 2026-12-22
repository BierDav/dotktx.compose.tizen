/*
 * tvscene.h: the C ABI between the Tizen TV host (C#, .NET 6 on the TV) and the scene library
 * (libtvscene.so: Quay's Kotlin UI compiled by DotKt and NativeAOT, or native/stub/tvscene_stub.c).
 *
 * The HOST owns the window, the GL context, the remote and the video player. The SCENE draws and decides.
 * The host calls the tvs_* functions, which the scene library exports. The scene calls the function
 * pointers in tvs_host_callbacks, which it gets in tvs_init.
 *
 * THREADS
 *   GL thread      DALi's render thread, with the EGL context current. Every tvs_* function except
 *                  tvs_abi_version runs here, one at a time, never nested. It is not the UI thread and not
 *                  a thread the scene created. Everything the scene does in a call blocks the frame.
 *   Any thread     tvs_abi_version, and every callback into the host. Callbacks return at once: the host
 *                  copies the arguments and does the work later on its own UI thread. A callback made from
 *                  inside a tvs_* call never calls back into the scene before that call has returned.
 *   After a tvs_dispose has returned, the scene must make no more callbacks: stop its threads first.
 *
 * RULES THAT KEEP THE ABI SAFE
 *   - No floating-point value is passed or returned directly, only inside structs behind pointers. So the
 *     calls are the same machine code for the soft-float (armel) and hard-float (armhf) conventions.
 *   - No struct is passed or returned by value. Every member has a fixed width and its natural alignment,
 *     padded explicitly (except after a last pointer), so ARM and x86-64 differ only in their pointers.
 *   - Every struct starts with struct_size, set by whoever fills it in. Members are only appended, never inside
 *     the padding at the end of the struct before; a reader ignores members beyond struct_size and takes the ones
 *     a shorter struct lacks as 0.
 *   - Strings are NUL-terminated UTF-8. A pointer (string, array or struct) is valid only during the call
 *     that passes it: copy what you keep. A NULL string means "none".
 *   - No exception may cross the boundary, in either direction. Catch, log, and return an error.
 *   - Reserved members are 0.
 *
 * VERSIONS
 *   1  The first one.
 *   2  For the player: every command carries the request_id of its stream and a command_id, OPEN takes HTTP headers,
 *      and the state says which command and which seek it already includes, the kind of an error, the buffered range
 *      and a live stream's window. TVS_VIDEO_CROP. "Since 2" marks the new members. A scene has to:
 *        - set request_id and command_id in every tvs_player_command (0 still works, but then a command meant for
 *          an earlier stream reaches the new one, and the state's command_id and seek_id say nothing);
 *        - return 2 from tvs_abi_version and expect abi_version 2 in tvs_init.
 *      A host of version 2 also runs a scene of version 1: it passes that version in tvs_init, and the longer structs.
 */
#ifndef TVSCENE_H
#define TVSCENE_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

#define TVS_ABI_VERSION 2

#if defined(__GNUC__)
#define TVS_EXPORT __attribute__((visibility("default")))
#else
#define TVS_EXPORT
#endif

/* Results. Functions that answer a question return >= 0; every error is negative. */
#define TVS_OK 0
#define TVS_ERR_FAILED (-1)      /* anything else; the scene logs the reason */
#define TVS_ERR_ABI_VERSION (-2) /* the host speaks another TVS_ABI_VERSION */
#define TVS_ERR_ARGUMENT (-3)
#define TVS_ERR_GL (-4) /* no usable GL context or functions */

/* The scene's own object. The host only hands it back. */
typedef struct tvs_scene tvs_scene;

/* ---- callbacks: scene -> host. Any thread, return at once. ctx is tvs_host_callbacks.ctx. ---- */

typedef enum {
    TVS_LOG_DEBUG = 0,
    TVS_LOG_INFO = 1,
    TVS_LOG_WARN = 2,
    TVS_LOG_ERROR = 3
} tvs_log_level;

typedef enum {
    TVS_PLAYER_OPEN = 1,            /* url, position_ms (start), flag (play when ready), request_id */
    TVS_PLAYER_CLOSE = 2,           /* releases the player and the video plane */
    TVS_PLAYER_PLAY = 3,
    TVS_PLAYER_PAUSE = 4,
    TVS_PLAYER_SEEK = 5,            /* position_ms; its command_id comes back as tvs_player_state.seek_id */
    TVS_PLAYER_SELECT_AUDIO = 6,    /* track: tvs_track.index */
    TVS_PLAYER_SELECT_SUBTITLE = 7, /* track: tvs_track.index, or -1 for off */
    TVS_PLAYER_SET_VOLUME = 8,      /* value: 0..1 */
    TVS_PLAYER_SET_RATE = 9,        /* value: 1 = normal speed */
    TVS_PLAYER_CLEAR_ERROR = 10
} tvs_player_command_type;

typedef struct {
    uint32_t struct_size;
    int32_t type;        /* tvs_player_command_type */
    int64_t position_ms;
    int32_t request_id;  /* the stream, a number the scene chooses in OPEN: comes back in its every tvs_player_state.
                            Since 2 also in the other commands, which the host drops when another stream is open.
                            0 there means the open one. */
    int32_t track;
    float value;
    int32_t flag;
    const char *url;
    /* Since 2. Counts up from 1 within a stream, OPEN included. */
#if UINTPTR_MAX == UINT32_MAX
    uint32_t reserved;
#endif
    int64_t command_id;
    /* Since 2, OPEN only: HTTP request headers for the playlists and segments, "Name: value" lines separated by \n, or
     * NULL. The TV's player can only send Cookie and User-Agent; with any other header the stream fails. */
    const char *headers;
} tvs_player_command;

typedef enum {
    TVS_VIDEO_FILL = 0, /* the whole window, letterboxed; the rectangle is ignored */
    TVS_VIDEO_RECT = 1, /* letterboxed inside the rectangle */
    TVS_VIDEO_HIDDEN = 2,
    TVS_VIDEO_CROP = 3  /* since 2: fills the rectangle; what sticks out of it is cut off where the TV can */
} tvs_video_mode;

/* Where the video plane shows, in surface pixels from the top left (those of tvs_init and tvs_resize).
 * The plane lies under the GL surface: draw alpha 0 where the video must show. */
typedef struct {
    uint32_t struct_size;
    int32_t mode; /* tvs_video_mode */
    int32_t x, y, width, height;
} tvs_video_rect;

typedef struct {
    uint32_t struct_size;
    uint32_t reserved;
    void *ctx;
    void (*log)(void *ctx, int32_t level, const char *message);
    /* Leaves the app. The host answers with tvs_dispose on the GL thread when it can. */
    void (*exit)(void *ctx);
    /* Opens an http(s) URL in the TV's own browser; other schemes are dropped. */
    void (*open_browser)(void *ctx, const char *url);
    /* Commands run in the order they were given. The outcome arrives through tvs_player_state_changed. */
    void (*player_command)(void *ctx, const tvs_player_command *command);
    void (*video_rect)(void *ctx, const tvs_video_rect *rect);
} tvs_host_callbacks;

/* ---- host -> scene ---- */

/* Finds a GLES 3 or EGL function by name (eglGetProcAddress), or returns NULL. GL thread only. */
typedef void *(*tvs_get_proc_address)(const char *name);

typedef struct {
    uint32_t struct_size;
    uint32_t abi_version; /* the version both speak: the scene's, unless the host refused it */
    int32_t width, height; /* surface size in pixels */
    float density;         /* pixels per dp: 2.0 on a 1920 pixel wide surface (960 dp) */
    uint32_t reserved;
    tvs_get_proc_address get_proc_address;
    const tvs_host_callbacks *callbacks; /* the struct is valid during tvs_init only: copy it.
                                            Its function pointers and ctx last until tvs_dispose returns. */
    const char *data_dir;  /* the app's private, persistent directory, without a trailing slash */
    const char *cache_dir; /* may be emptied by the system */
    const char *locale;    /* BCP 47, e.g. "de-AT" */
} tvs_init_params;

typedef struct {
    uint32_t struct_size;
    int32_t width, height;
    float density;
} tvs_resize_params;

typedef struct {
    uint32_t struct_size;
    uint32_t framebuffer; /* GL framebuffer object to draw into; also the one bound on entry */
    int32_t width, height;
    int64_t time_nanos;   /* monotonic; the same clock for every frame */
} tvs_frame_params;

typedef enum { TVS_KEY_DOWN = 0, TVS_KEY_UP = 1 } tvs_key_action;

typedef enum {
    TVS_KEY_UNKNOWN = 0, /* see platform_name */
    TVS_KEY_DPAD_UP = 1,
    TVS_KEY_DPAD_DOWN = 2,
    TVS_KEY_DPAD_LEFT = 3,
    TVS_KEY_DPAD_RIGHT = 4,
    TVS_KEY_ENTER = 5,
    TVS_KEY_BACK = 6,
    TVS_KEY_EXIT = 7,
    TVS_KEY_MENU = 8,
    TVS_KEY_PLAY_PAUSE = 9,
    TVS_KEY_PLAY = 10,
    TVS_KEY_PAUSE = 11,
    TVS_KEY_STOP = 12,
    TVS_KEY_REWIND = 13,
    TVS_KEY_FAST_FORWARD = 14,
    TVS_KEY_PREVIOUS = 15,
    TVS_KEY_NEXT = 16,
    TVS_KEY_CHANNEL_UP = 17,
    TVS_KEY_CHANNEL_DOWN = 18,
    TVS_KEY_DIGIT_0 = 19, /* .. TVS_KEY_DIGIT_0 + 9 */
    TVS_KEY_DIGIT_9 = 28,
    TVS_KEY_RED = 29,
    TVS_KEY_GREEN = 30,
    TVS_KEY_YELLOW = 31,
    TVS_KEY_BLUE = 32,
    TVS_KEY_INFO = 33
} tvs_key;

typedef struct {
    uint32_t struct_size;
    int32_t key;       /* tvs_key */
    int32_t action;    /* tvs_key_action */
    int32_t is_repeat; /* 1 for the downs that follow while a key is held */
    int64_t time_millis;
    const char *platform_name; /* Tizen's name, e.g. "XF86Back" */
} tvs_key_event;

typedef enum {
    TVS_PHASE_IDLE = 0,
    TVS_PHASE_OPENING = 1,
    TVS_PHASE_READY = 2, /* plays or stands: see play_when_ready */
    TVS_PHASE_ENDED = 3,
    TVS_PHASE_FAILED = 4
} tvs_player_phase;

typedef enum { /* since 2 */
    TVS_ERROR_NONE = 0,    /* no error, or a host of version 1 */
    TVS_ERROR_UNKNOWN = 1, /* anything else, e.g. another app took the player */
    TVS_ERROR_SOURCE = 2,  /* no such stream, or not one the TV can read */
    TVS_ERROR_NETWORK = 3,
    TVS_ERROR_CODEC = 4
} tvs_error_kind;

typedef struct {
    int32_t index; /* what TVS_PLAYER_SELECT_* takes */
    uint32_t reserved;
    const char *language; /* BCP 47 or ISO 639, or NULL */
    const char *label;    /* or NULL */
} tvs_track;

typedef struct {
    uint32_t struct_size;
    int32_t request_id; /* of the OPEN this state belongs to; drop states of an earlier one */
    int32_t phase;      /* tvs_player_phase */
    int32_t play_when_ready; /* since 2: 0 with a command_id not older than the last PLAY means the TV paused by itself */
    int32_t buffering;       /* it waits for media where it stands, or still seeks */
    int32_t video_width, video_height; /* 0 until known */
    int32_t selected_audio;            /* -1: none */
    int32_t selected_subtitle;         /* -1: off */
    float volume;
    float rate;
    uint32_t reserved;
    int64_t position_ms;
    int64_t duration_ms; /* 0 until known, and for a live stream */
    const tvs_track *audio_tracks;
    const tvs_track *subtitle_tracks;
    int32_t audio_track_count;
    int32_t subtitle_track_count;
    const char *cue;   /* the subtitle text to show now, or NULL */
    const char *error; /* set in TVS_PHASE_FAILED */
    /* Since 2, to the end. */
    int64_t command_id; /* the newest command of this stream that the state includes. States older than a command say
                           nothing about it: ignore the ENDED that comes right after a SEEK was sent, for example. */
    int64_t seek_id;    /* the command_id of the newest SEEK that landed. Of several in a row only the last one runs. */
    int64_t buffered_start_ms, buffered_end_ms; /* what is loaded around the position; both 0 when unknown */
    int64_t seekable_start_ms, seekable_end_ms; /* a live stream's window; both 0 when unknown or not live */
    int32_t is_live;
    int32_t error_kind; /* tvs_error_kind */
} tvs_player_state;

/* Any thread, before anything else. Returns TVS_ABI_VERSION. The host refuses a version it does not know. */
TVS_EXPORT uint32_t tvs_abi_version(void);

/* GL thread, once the context is current. On TVS_OK *out_scene is set. If the system drops the GL context,
 * the host disposes the scene and calls tvs_init again, so a process can see several scenes, one at a time. */
TVS_EXPORT int32_t tvs_init(const tvs_init_params *params, tvs_scene **out_scene);

/* GL thread, between frames, when the size or density changed. Not called for the size given to tvs_init. */
TVS_EXPORT int32_t tvs_resize(tvs_scene *scene, const tvs_resize_params *params);

/* GL thread, for every frame of the display. Draws into params->framebuffer. DALi changes GL state between
 * frames, so assume none. Returns 1 when it drew, 0 when the last frame still stands (then it must not have
 * touched the framebuffer), or an error; the host logs an error and goes on. */
TVS_EXPORT int32_t tvs_frame(tvs_scene *scene, const tvs_frame_params *params);

/* GL thread, before the frame that shows its effect, in the order pressed. Returns 1 if the scene used the
 * key, 0 if not. The host leaves the app on the up of a Back or Exit key the scene did not use. */
TVS_EXPORT int32_t tvs_key_event_received(tvs_scene *scene, const tvs_key_event *event);

/* GL thread, before a frame. Only the newest state is delivered: states between two frames are skipped. */
TVS_EXPORT int32_t tvs_player_state_changed(tvs_scene *scene, const tvs_player_state *state);

/* GL thread, context still current. Frees the scene and its GL objects. No callbacks after it returns.
 * If the process is ending, the host may not get the chance to call it. */
TVS_EXPORT void tvs_dispose(tvs_scene *scene);

/* ---- layout checks: the C# side asserts the same numbers (NativeSceneAbi.cs) ---- */

#if defined(__cplusplus)
#define TVS_ASSERT(c, m) static_assert(c, m)
#else
#define TVS_ASSERT(c, m) _Static_assert(c, m)
#endif
#define TVS_SIZE(type, size32, size64) \
    TVS_ASSERT(sizeof(type) == (sizeof(void *) == 4 ? (size32) : (size64)), #type " has an unexpected size")

TVS_SIZE(tvs_player_command, 56, 56);
/* What version 1 did not have starts after all of its struct, padding included. */
TVS_ASSERT(offsetof(tvs_player_command, command_id) == 40, "tvs_player_command changed for version 1");
TVS_ASSERT(offsetof(tvs_player_state, command_id) == (sizeof(void *) == 4 ? 88 : 104), "tvs_player_state changed for version 1");
TVS_SIZE(tvs_video_rect, 24, 24);
TVS_SIZE(tvs_host_callbacks, 32, 56);
TVS_SIZE(tvs_init_params, 44, 64);
TVS_SIZE(tvs_resize_params, 16, 16);
TVS_SIZE(tvs_frame_params, 24, 24);
TVS_SIZE(tvs_key_event, 32, 32);
TVS_SIZE(tvs_track, 16, 24);
TVS_SIZE(tvs_player_state, 144, 160);

#ifdef __cplusplus
}
#endif

#endif /* TVSCENE_H */
