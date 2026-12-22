#!/bin/sh
# make.sh <out dir>: the test streams PlayerSample carries, packaged as Quay's server packages videos
# (server/internal/media/renditions.go): HLS with fMP4 segments of 6 s, HEVC tagged hvc1, each audio track a rendition
# if there are several, each subtitle track one .vtt in a playlist of its own, names like audio_1.
# The picture is testsrc2, which shows its own time. Needs ffmpeg with libx265 and libx264.
set -eu
out=$1
mkdir -p "$out/film" "$out/h264" "$out/ac3" "$out/eac3"
ff() { ffmpeg -hide_banner -loglevel error -nostdin -y "$@"; }
x265="-c:v libx265 -preset veryfast -crf 30 -tag:v hvc1 -x265-params log-level=error:keyint=48"

# 60 s, HEVC Main10, two languages (a low and a high tone), two subtitle tracks.
(cd "$out/film" && ff -f lavfi -i testsrc2=s=1280x720:r=24:d=60 -f lavfi -i sine=f=330:r=48000:d=60 -f lavfi -i sine=f=880:r=48000:d=60 \
  -map 0 -map 1 -map 2 $x265 -pix_fmt yuv420p10le -c:a aac -b:a 96k -ac 2 \
  -f hls -hls_playlist_type vod -hls_time 6 -hls_segment_type fmp4 -master_pl_name master.m3u8 \
  -var_stream_map "v:0,agroup:audio,name:main a:0,agroup:audio,name:audio-0,language:eng,default:yes a:1,agroup:audio,name:audio-1,language:deu,default:no" \
  -hls_fmp4_init_filename init-%v.mp4 -hls_segment_filename segment-%v-%06d.m4s %v.m3u8) & film=$!

# A cue every 2 s, shown for 1.5 s, in italics to see what becomes of tags.
i=0
for language in eng deu; do
  awk -v l=$language 'BEGIN { print "WEBVTT\n"; for (t = 0; t < 60; t += 2) printf "00:%02d.000 --> 00:%02d.500\n<i>%s</i> %d s\n\n", t, t + 1, l, t }' > "$out/film/subtitles-$i.vtt"
  printf '#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-TARGETDURATION:60\n#EXT-X-PLAYLIST-TYPE:VOD\n#EXTINF:60.000,\nsubtitles-%d.vtt\n#EXT-X-ENDLIST\n' $i > "$out/film/subtitles-$i.m3u8"
  i=$((i + 1))
done

# 14 s each, with the only audio track inside the video's segments.
one() { # <name> <ffmpeg's codec options>
  dir=$1; shift
  (cd "$out/$dir" && ff -f lavfi -i testsrc2=s=1280x720:r=24:d=14 -f lavfi -i sine=f=440:r=48000:d=14 -map 0 -map 1 "$@" \
    -f hls -hls_playlist_type vod -hls_time 6 -hls_segment_type fmp4 -master_pl_name master.m3u8 \
    -hls_fmp4_init_filename init.mp4 -hls_segment_filename segment-%06d.m4s main.m3u8)
}
one h264 -c:v libx264 -preset veryfast -crf 28 -g 48 -pix_fmt yuv420p -c:a aac -ac 2 & h264=$!
one ac3 $x265 -pix_fmt yuv420p -c:a ac3 -b:a 384k -ac 6 & ac3=$!
one eac3 $x265 -pix_fmt yuv420p -c:a eac3 -b:a 384k -ac 6 & eac3=$!
for job in $film $h264 $ac3 $eac3; do wait $job; done

awk '/^#EXT-X-STREAM-INF:/ && !done { done = 1
    print "#EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID=\"subtitles\",NAME=\"Track 1\",LANGUAGE=\"eng\",AUTOSELECT=YES,DEFAULT=NO,FORCED=NO,URI=\"subtitles-0.m3u8\""
    print "#EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID=\"subtitles\",NAME=\"Track 2\",LANGUAGE=\"deu\",AUTOSELECT=YES,DEFAULT=NO,FORCED=NO,URI=\"subtitles-1.m3u8\"" }
  /^#EXT-X-STREAM-INF:/ { print $0 ",SUBTITLES=\"subtitles\""; next } NF' "$out/film/master.m3u8" > "$out/film/master.tmp"
mv "$out/film/master.tmp" "$out/film/master.m3u8"
du -sh "$out"
