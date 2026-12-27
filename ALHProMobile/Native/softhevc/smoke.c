// Run on-device with LD_LIBRARY_PATH pointing at libalhhevc.so. Decode the
// Annex B file independently to verify the coded geometry and frame count.
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
typedef struct writer writer;
extern writer *alh_hevc_open(int, int, int, int, int, int, int, const uint8_t **, int *);
extern int alh_hevc_encode(writer *, const uint8_t *, int, const uint8_t **, int *);
extern void alh_hevc_close(writer *);

static int encode_clip(char **argv) {
    int w = atoi(argv[1]), h = atoi(argv[2]), frames = atoi(argv[3]), size, key;
    const uint8_t *out;
    int fps = argv[5] && argv[6] ? atoi(argv[6]) : 60;
    writer *enc = alh_hevc_open(w,h,fps,21,4,1,0,&out,&size);
    if (!enc || size <= 0 || frames <= 0) return 2;
    FILE *file = fopen(argv[4], "wb");
    if (!file || fwrite(out,1,size,file) != size) return 3;
    int length = w*h*3/2;
    uint8_t *in = malloc(length);
    if (!in) return 4;
    memset(in,128,length);
    // Distinguishable U/V rows reveal a swapped plane or a wrong chroma stride.
    for (int y=0; y<h/2; y++)
        for (int x=0; x<w/2; x++) {
            in[w*h + y*w/2+x] = x < w/4 ? 72 : 176;
            in[w*h*5/4 + y*w/2+x] = y < h/4 ? 196 : 96;
        }
    if (alh_hevc_encode(enc,in,length-1,&out,&key) >= 0) return 5;
    for (int i=0; i<frames; i++) {
        for (int y=0; y<h; y++)
            for (int x=0; x<w; x++)
                in[y*w+x] = 16 + ((x + i * 13) / 37 + y / 60) % 9 * 24;
        size = alh_hevc_encode(enc,in,length,&out,&key);
        if (size <= 0 || (i==0 && !key) || fwrite(out,1,size,file) != size) return 6;
        printf("sample %d bytes %d key %d\n",i,size,key);
    }
    free(in);
    fclose(file);
    alh_hevc_close(enc);
    return 0;
}

int main(int argc, char **argv) {
    if (argc < 5 || argc > 7) return 1;
    // Repeated calls in ONE process exercise Android's mutex lifetime checks.
    int count = argc >= 6 ? atoi(argv[5]) : 1;
    if (count < 1 || count > 1000) return 1;
    for (int i=0; i<count; i++) {
        int rc = encode_clip(argv);
        if (rc != 0) return rc;
    }
    printf("completed %d sessions\n", count);
    return 0;
}
