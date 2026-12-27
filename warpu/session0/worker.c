// SPDX-License-Identifier: MIT
// CI fixture only. Link the pinned test core locally. No ROM, desktop or audio endpoint.
#include "libretro.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#ifdef _WIN32
  #include "surface.h"
#endif

static unsigned tick, frames, polls, samples;
static bool player_b, signal_seen, xrgb;

static bool environment(unsigned cmd, void *data) {
  if (cmd == RETRO_ENVIRONMENT_SET_PIXEL_FORMAT) {
    xrgb = *(enum retro_pixel_format *) data == RETRO_PIXEL_FORMAT_XRGB8888;
    return xrgb;
  }
  return cmd == RETRO_ENVIRONMENT_SET_SUPPORT_NO_GAME;
}

static void video(const void *pixels, unsigned width, unsigned height, size_t pitch) {
  if (!pixels || !xrgb || width != 320 || height != 240 || pitch < width * 4 || frames != tick) {
    exit(4);
  }
#ifdef _WIN32
  if (!tick) {
    HRESULT hw = test_surface(D3D_DRIVER_TYPE_HARDWARE, pixels, (UINT) pitch);
    HRESULT warp = test_surface(D3D_DRIVER_TYPE_WARP, pixels, (UINT) pitch);
    fprintf(stderr, "D3D11 hardware=0x%08lx WARP=0x%08lx\n", (unsigned long) hw, (unsigned long) warp);
    if (FAILED(hw) && FAILED(warp)) {
      exit(7);
    }
  }
#endif
  uint32_t hash = 2166136261u;
  for (unsigned y = 0; y < height; ++y) {
    const uint8_t *row = (const uint8_t *) pixels + y * pitch;
    for (unsigned x = 0; x < width * 4; ++x) {
      hash = (hash ^ row[x]) * 16777619u;
    }
  }
  printf("%08x\n", (unsigned) hash);
  ++frames;
}

static void audio(int16_t l, int16_t r) {
  signal_seen |= l != 0 || r != 0;
  ++samples;
}

static size_t batch(const int16_t *pcm, size_t count) {
  for (size_t i = 0; i < count; ++i) {
    audio(pcm[2 * i], pcm[2 * i + 1]);
  }
  return count;
}

static void poll_input(void) {
  ++polls;
}

static int16_t input(unsigned port, unsigned device, unsigned index, unsigned id) {
  return player_b && !port && !index && device == RETRO_DEVICE_JOYPAD &&
         id == RETRO_DEVICE_ID_JOYPAD_RIGHT && tick >= 30 && tick < 60;
}

int main(int argc, char **argv) {
  if (argc != 2 || (strcmp(argv[1], "A") && strcmp(argv[1], "B"))) {
    return 2;
  }
  player_b = argv[1][0] == 'B';
  retro_set_environment(environment);
  retro_set_video_refresh(video);
  retro_set_audio_sample(audio);
  retro_set_audio_sample_batch(batch);
  retro_set_input_poll(poll_input);
  retro_set_input_state(input);
  retro_init();
  if (!retro_load_game(NULL)) {
    return 3;
  }
  // With redirected stdin the supervisor releases both workers after both are ready.
  puts("ready");
  fflush(stdout);
  if (getchar() != 'g') {
    return 5;
  }
  for (tick = 0; tick < 120; ++tick) {
    retro_run();
  }
  retro_unload_game();
  retro_deinit();
  printf("frames=%u stereo=%u polls=%u\n", frames, samples, polls);
  return frames == 120 && samples == 60000 && polls == 120 && signal_seen ? 0 : 6;
}
