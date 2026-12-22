/* Loads the library without any .NET around it: host <library>. Boundary checks only. */
#include <dlfcn.h>
#include <math.h>
#include <stdio.h>
static float callback(float x, double y) { return x * 10 + (float)y; }
int main(int argc, char **argv) {
  void *lib = argc > 1 ? dlopen(argv[1], RTLD_NOW) : 0;
  if (!lib) { printf("FAIL dlopen: %s\n", dlerror()); return 1; }
  int (*runtime)(char *, int) = (int (*)(char *, int))dlsym(lib, "hello_runtime");
  double (*mix)(float, double, int, float, float (*)(float, double)) =
      (double (*)(float, double, int, float, float (*)(float, double)))dlsym(lib, "hello_mix");
  int (*null_deref)(void) = (int (*)(void))dlsym(lib, "hello_null_deref");
  int (*gc)(int) = (int (*)(int))dlsym(lib, "hello_gc");
  char text[256];
  runtime(text, sizeof text);
  double m = mix(1.5f, 2.25, 3, 0.5f, callback), want = 20.0625 + sinf(1.5f);
  int n = null_deref(), g = gc(20), ok = fabs(m - want) < 1e-5 && n == 1 && g >= 20;
  printf("library runs %s\nmix %f (want %f)\nnull dereference %d\ncollections %d\n%s\n", text, m, want, n, g, ok ? "OK" : "FAILED");
  return !ok;
}
