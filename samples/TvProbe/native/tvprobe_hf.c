/* libtvprobe_hf.so: the same float function with the hard-float convention (arm-linux-gnueabihf), and no
 * dependency at all. On a soft-float system it either does not load or gets its floats from the wrong registers. */
__attribute__((visibility("default"))) float tvp_addf(float a, float b) { return a + b * 2; }
