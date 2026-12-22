/*
 * A small scene in C that implements native/include/tvscene.h, to test the host without Kotlin. It draws with
 * scissored clears only: a row of cards with a focus frame, a bar that sweeps (frames arrive), and the player's
 * position. It logs every call with its values, which tests/SceneAbiTest compares.
 *
 *   Left/Right  move the focus          Enter on card 1  open the demo stream, then play/pause
 *   Back        not used: the host exits          card 2  the video in a rectangle / full screen
 *                                                 card 3  open a page in the TV's browser
 *                                                 card 4  exit, asked for from another thread
 *   Red         types into a text field: logs what the keyboard sends, and hides it after its action key
 */
#include "tvscene.h"

#include <pthread.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define CARDS 4
#define DEMO_URL "https://devstreaming-cdn.apple.com/videos/streaming/examples/bipbop_adv_example_hevc/master.m3u8"
#define PAGE_URL "https://www.samsung.com/"

#define GL_COLOR_BUFFER_BIT 0x4000
#define GL_SCISSOR_TEST 0x0C11
#define GL_FRAMEBUFFER 0x8D40

struct tvs_scene {
    tvs_host_callbacks host;
    int32_t width, height;
    float density;
    int32_t focus;
    int32_t request_id;
    int64_t command_id;
    int32_t in_rect;
    int32_t phase, play_when_ready;
    int64_t position_ms, duration_ms;
    int64_t frames;
    int32_t text_session;
    int32_t text_revision;
    pthread_t exit_thread;
    int exit_thread_runs;
    void (*bind_framebuffer)(uint32_t target, uint32_t framebuffer);
    void (*viewport)(int32_t x, int32_t y, int32_t width, int32_t height);
    void (*scissor)(int32_t x, int32_t y, int32_t width, int32_t height);
    void (*enable)(uint32_t what);
    void (*disable)(uint32_t what);
    void (*clear_color)(float r, float g, float b, float a);
    void (*clear)(uint32_t what);
};

static void say(tvs_scene *s, int32_t level, const char *format, ...) {
    char text[512];
    va_list args;
    va_start(args, format);
    vsnprintf(text, sizeof text, format, args);
    va_end(args);
    s->host.log(s->host.ctx, level, text);
}

static const char *or_none(const char *s) { return s ? s : "(none)"; }

uint32_t tvs_abi_version(void) { return TVS_ABI_VERSION; }

int32_t tvs_init(const tvs_init_params *p, tvs_scene **out_scene) {
    if (!p || !out_scene || p->struct_size < sizeof *p || !p->callbacks || p->callbacks->struct_size < sizeof *p->callbacks)
        return TVS_ERR_ARGUMENT;
    *out_scene = NULL;
    if (p->abi_version != TVS_ABI_VERSION) return TVS_ERR_ABI_VERSION;
    tvs_scene *s = calloc(1, sizeof *s);
    if (!s) return TVS_ERR_FAILED;
    s->host = *p->callbacks;
    s->width = p->width;
    s->height = p->height;
    s->density = p->density;
    *(void **)&s->bind_framebuffer = p->get_proc_address("glBindFramebuffer");
    *(void **)&s->viewport = p->get_proc_address("glViewport");
    *(void **)&s->scissor = p->get_proc_address("glScissor");
    *(void **)&s->enable = p->get_proc_address("glEnable");
    *(void **)&s->disable = p->get_proc_address("glDisable");
    *(void **)&s->clear_color = p->get_proc_address("glClearColor");
    *(void **)&s->clear = p->get_proc_address("glClear");
    if (!s->bind_framebuffer || !s->viewport || !s->scissor || !s->enable || !s->disable || !s->clear_color || !s->clear) {
        say(s, TVS_LOG_ERROR, "stub: GL functions are missing");
        free(s);
        return TVS_ERR_GL;
    }
    say(s, TVS_LOG_INFO, "stub: init %dx%d density %.2f data %s cache %s locale %s", (int)s->width, (int)s->height, s->density,
        or_none(p->data_dir), or_none(p->cache_dir), or_none(p->locale));
    say(s, TVS_LOG_INFO, "stub: device %s time zone %s key %d bytes, first %d last %d offset %d", or_none(p->device_name), or_none(p->time_zone),
        (int)p->storage_key_size, p->storage_key_size ? p->storage_key[0] : -1, p->storage_key_size ? p->storage_key[p->storage_key_size - 1] : -1, (int)p->utc_offset_minutes);
    *out_scene = s;
    return TVS_OK;
}

int32_t tvs_resize(tvs_scene *s, const tvs_resize_params *p) {
    s->width = p->width;
    s->height = p->height;
    s->density = p->density;
    say(s, TVS_LOG_INFO, "stub: resize %dx%d density %.2f", (int)s->width, (int)s->height, s->density);
    return TVS_OK;
}

/* A filled rectangle, in dp from the top left. GL counts from the bottom. */
static void fill(tvs_scene *s, float x, float y, float w, float h, float r, float g, float b, float a) {
    float d = s->density;
    s->scissor((int32_t)(x * d), s->height - (int32_t)((y + h) * d), (int32_t)(w * d), (int32_t)(h * d));
    s->clear_color(r, g, b, a);
    s->clear(GL_COLOR_BUFFER_BIT);
}

int32_t tvs_frame(tvs_scene *s, const tvs_frame_params *p) {
    float dp_width = (float)p->width / s->density, dp_height = (float)p->height / s->density;
    if (s->frames++ == 0)
        say(s, TVS_LOG_INFO, "stub: first frame, framebuffer %u, %dx%d, at %lld ns", (unsigned)p->framebuffer, (int)p->width,
            (int)p->height, (long long)p->time_nanos);
    s->bind_framebuffer(GL_FRAMEBUFFER, p->framebuffer);
    s->viewport(0, 0, p->width, p->height);
    s->disable(GL_SCISSOR_TEST);
    /* Transparent, so the video plane shows; dark while there is no video. */
    s->clear_color(0, 0, 0, s->phase == TVS_PHASE_READY ? 0.0f : 0.8f);
    s->clear(GL_COLOR_BUFFER_BIT);
    s->enable(GL_SCISSOR_TEST);
    fill(s, (float)(p->time_nanos / 1000000 % 4000) / 4000 * (dp_width - 8), 12, 8, 8, 1, 1, 1, 1);
    for (int i = 0; i < CARDS; i++) {
        float x = 48 + (float)i * 160, y = dp_height - 140;
        if (i == s->focus) fill(s, x - 4, y - 4, 152, 89, 1, 1, 1, 1);
        fill(s, x, y, 144, 81, 0.15f + 0.2f * (float)i, 0.35f, 0.75f - 0.15f * (float)i, 1);
    }
    if (s->duration_ms > 0) {
        float bar = dp_width - 96;
        fill(s, 48, dp_height - 36, bar, 4, 0.4f, 0.4f, 0.4f, 1);
        fill(s, 48, dp_height - 36, bar * (float)s->position_ms / (float)s->duration_ms, 4, 0.2f, 0.9f, 0.4f, 1);
    }
    s->disable(GL_SCISSOR_TEST);
    return 1;
}

static void command(tvs_scene *s, int32_t type, const char *url, int64_t position_ms, int32_t flag, float value) {
    tvs_player_command c;
    memset(&c, 0, sizeof c);
    c.struct_size = sizeof c;
    c.type = type;
    c.url = url;
    c.position_ms = position_ms;
    c.flag = flag;
    c.value = value;
    c.track = -1;
    if (type == TVS_PLAYER_OPEN) {
        s->request_id++;
        s->command_id = 0;
        c.headers = "Cookie: stub=\xc3\xa4\nUser-Agent: stub";
    }
    c.request_id = s->request_id;
    c.command_id = ++s->command_id;
    s->host.player_command(s->host.ctx, &c);
}

static void text_input(tvs_scene *s, int32_t session, const char *text, int32_t start, int32_t end) {
    tvs_text_input r;
    memset(&r, 0, sizeof r);
    r.struct_size = sizeof r;
    r.session_id = session;
    if (session) {
        r.revision = ++s->text_revision;
        r.layout = TVS_TEXT_URL;
        r.action = TVS_ACTION_GO;
        r.selection_start = start;
        r.selection_end = end;
        r.text = text;
    }
    s->host.text_input(s->host.ctx, &r);
}

static void *exit_later(void *p) {
    tvs_scene *s = p;
    s->host.exit(s->host.ctx);
    return NULL;
}

static void press(tvs_scene *s) {
    switch (s->focus) {
    case 0:
        if (s->phase == TVS_PHASE_READY) {
            command(s, s->play_when_ready ? TVS_PLAYER_PAUSE : TVS_PLAYER_PLAY, NULL, 0, 0, 0);
        } else {
            command(s, TVS_PLAYER_OPEN, DEMO_URL, 60000, 1, 0);
            command(s, TVS_PLAYER_SET_VOLUME, NULL, 0, 0, 0.75f);
        }
        break;
    case 1: {
        tvs_video_rect r = {sizeof r, TVS_VIDEO_FILL, 0, 0, 0, 0};
        s->in_rect = !s->in_rect;
        if (s->in_rect) {
            r.mode = TVS_VIDEO_RECT;
            r.x = s->width / 4;
            r.y = s->height / 8;
            r.width = s->width / 2;
            r.height = s->height / 2;
        }
        s->host.video_rect(s->host.ctx, &r);
        break;
    }
    case 2:
        s->host.open_browser(s->host.ctx, PAGE_URL);
        break;
    case 3:
        if (!s->exit_thread_runs) s->exit_thread_runs = pthread_create(&s->exit_thread, NULL, exit_later, s) == 0;
        break;
    }
}

int32_t tvs_key_event_received(tvs_scene *s, const tvs_key_event *e) {
    int down = e->action == TVS_KEY_DOWN;
    say(s, TVS_LOG_INFO, "stub: key %d action %d repeat %d at %lld %s", (int)e->key, (int)e->action, (int)e->is_repeat,
        (long long)e->time_millis, or_none(e->platform_name));
    switch (e->key) {
    case TVS_KEY_DPAD_LEFT:
        if (down && s->focus > 0) s->focus--;
        return 1;
    case TVS_KEY_DPAD_RIGHT:
        if (down && s->focus < CARDS - 1) s->focus++;
        return 1;
    case TVS_KEY_ENTER:
        if (down && !e->is_repeat) press(s);
        return 1;
    case TVS_KEY_RED:
        if (down && !e->is_repeat) {
            s->text_revision = 0;
            text_input(s, ++s->text_session, "https://\xc3\xa4", 8, 9);
        }
        return 1;
    default:
        return 0;
    }
}

static void say_tracks(tvs_scene *s, const char *kind, const tvs_track *tracks, int32_t count) {
    for (int32_t i = 0; i < count; i++)
        say(s, TVS_LOG_INFO, "stub: %s %d %s %s", kind, (int)tracks[i].index, or_none(tracks[i].language), or_none(tracks[i].label));
}

int32_t tvs_player_state_changed(tvs_scene *s, const tvs_player_state *p) {
    if (p->request_id != s->request_id) return TVS_OK;
    if (p->phase != s->phase || p->play_when_ready != s->play_when_ready) {
        say(s, TVS_LOG_INFO, "stub: player phase %d play %d buffering %d at %lld/%lld ms %dx%d volume %.2f rate %.2f audio %d subtitle %d",
            (int)p->phase, (int)p->play_when_ready, (int)p->buffering, (long long)p->position_ms, (long long)p->duration_ms,
            (int)p->video_width, (int)p->video_height, p->volume, p->rate, (int)p->selected_audio, (int)p->selected_subtitle);
        say_tracks(s, "audio", p->audio_tracks, p->audio_track_count);
        say_tracks(s, "subtitle", p->subtitle_tracks, p->subtitle_track_count);
        if (p->cue || p->error) say(s, TVS_LOG_INFO, "stub: cue %s error %s", or_none(p->cue), or_none(p->error));
        say(s, TVS_LOG_INFO, "stub: command %lld seek %lld buffered %lld-%lld live %d %lld-%lld error kind %d", (long long)p->command_id,
            (long long)p->seek_id, (long long)p->buffered_start_ms, (long long)p->buffered_end_ms, (int)p->is_live,
            (long long)p->seekable_start_ms, (long long)p->seekable_end_ms, (int)p->error_kind);
    }
    s->phase = p->phase;
    s->play_when_ready = p->play_when_ready;
    s->position_ms = p->position_ms;
    s->duration_ms = p->duration_ms;
    return TVS_OK;
}

int32_t tvs_text_input_changed(tvs_scene *s, const tvs_text_input_state *p) {
    say(s, TVS_LOG_INFO, "stub: text session %d revision %d event %d selection %d-%d %s", (int)p->session_id, (int)p->revision, (int)p->event,
        (int)p->selection_start, (int)p->selection_end, or_none(p->text));
    if (p->session_id != s->text_session) return TVS_OK;
    if (p->event == TVS_TEXT_ACTION) text_input(s, 0, NULL, 0, 0);
    /* A scene that does not want what was typed. */
    if (p->event == TVS_TEXT_CHANGED && p->text && strcmp(p->text, "no") == 0) text_input(s, s->text_session, "yes", 3, 3);
    return TVS_OK;
}

/* Another thread than the rest, so it touches nothing they change. */
int32_t tvs_app_event(tvs_scene *s, int32_t type) {
    say(s, TVS_LOG_INFO, "stub: app event %d", (int)type);
    return TVS_OK;
}

void tvs_dispose(tvs_scene *s) {
    if (s->exit_thread_runs) pthread_join(s->exit_thread, NULL); /* no callbacks after this returns */
    say(s, TVS_LOG_INFO, "stub: dispose after %lld frames", (long long)s->frames);
    free(s);
}
