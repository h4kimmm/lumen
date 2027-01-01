// Ponte fra LUMEN e LibRaw: poche funzioni in C, che leggono il file attraverso lo stream di .NET.
// Così il file resta aperto in sola lettura e non blocca chi, intanto, lo sposta o lo elimina.
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <ctime>
#include <memory>
#include <new>
#include <vector>
#include "libraw/libraw.h"

#ifdef _WIN32
#define ESPORTA extern "C" __declspec(dllexport)
#else
#define ESPORTA extern "C" __attribute__((visibility("default")))
#endif

// Legge fino a "count" byte da "offset". Restituisce quanti ne ha letti, o -1 se il disco non risponde.
typedef int32_t (*ReadAt)(void *context, int64_t offset, void *buffer, int32_t count);

namespace
{
class Stream final : public LibRaw_abstract_datastream
{
  static const int Block = 64 * 1024;
  ReadAt read_;
  void *context_;
  INT64 length_, at_ = 0, start_ = 0;
  std::vector<unsigned char> block_;
  int filled_ = 0;

  bool Fill(INT64 offset)
  {
    if (offset >= start_ && offset < start_ + filled_) return true;
    if (offset < 0 || offset >= length_) return false;
    start_ = offset;
    filled_ = std::max(0, read_(context_, offset, block_.data(), Block));
    return filled_ > 0;
  }

public:
  Stream(ReadAt read, void *context, INT64 length) : read_(read), context_(context), length_(length), block_(Block) {}
  int valid() override { return length_ > 0; }
  INT64 tell() override { return at_; }
  INT64 size() override { return length_; }
  int eof() override { return at_ >= length_; }

  int read(void *to, size_t size, size_t count) override
  {
    if (size == 0 || count == 0) return 0;
    auto *out = static_cast<unsigned char *>(to);
    INT64 left = std::min<INT64>(INT64(size) * INT64(count), length_ - at_), done = 0;
    while (left > 0)
    {
      // Le letture grandi vanno dritte a destinazione, senza passare dal blocco.
      if (left >= Block && !(at_ >= start_ && at_ < start_ + filled_))
      {
        int got = read_(context_, at_, out + done, int32_t(std::min<INT64>(left, 1 << 30)));
        if (got <= 0) break;
        at_ += got; done += got; left -= got;
        continue;
      }
      if (!Fill(at_)) break;
      INT64 piece = std::min(left, start_ + filled_ - at_);
      memcpy(out + done, block_.data() + (at_ - start_), size_t(piece));
      at_ += piece; done += piece; left -= piece;
    }
    return int((done + INT64(size) - 1) / INT64(size));
  }

  int seek(INT64 offset, int whence) override
  {
    INT64 to = whence == SEEK_SET ? offset : whence == SEEK_CUR ? at_ + offset : length_ + offset;
    at_ = std::max<INT64>(0, std::min(to, length_));
    return 0;
  }

  int get_char() override { return Fill(at_) ? block_[size_t(at_++ - start_)] : -1; }

  char *gets(char *to, int size) override
  {
    if (size < 1 || at_ >= length_) return nullptr;
    int n = 0;
    while (n < size - 1)
    {
      int c = get_char();
      if (c < 0) break;
      to[n++] = char(c);
      if (c == '\n') break;
    }
    to[n] = 0;
    return to;
  }

  int scanf_one(const char *format, void *value) override
  {
    char text[25] = {};
    INT64 from = at_;
    read(text, 1, 24);
    at_ = from;
    int found = sscanf(text, format, value);
    if (found > 0)
      for (int n = 0; n < 24 && at_ < length_ - 1; n++)
      {
        at_++;
        int c = get_char();
        at_--;
        if (c <= 0 || c == ' ' || c == '\t' || c == '\n') break;
      }
    return found;
  }
};

struct Photo
{
  Stream stream;
  LibRaw raw;
  libraw_processed_image_t *image = nullptr;
  libraw_image_sizes_t whole = {};
  Photo(ReadAt read, void *context, INT64 length) : stream(read, context, length) {}
  ~Photo() { if (image) LibRaw::dcraw_clear_mem(image); }
};
} // namespace

// Le misure sono quelle prima della rotazione. I testi sono in UTF-8 e finiscono con zero.
struct RawInfo
{
  int32_t width, height, flip;
  int32_t year, month, day, hour, minute, second;
  float iso, exposure, aperture, focal;
  char make[64], model[64], lens[128];
};

struct RawImage
{
  const void *data;
  int64_t length;
  int32_t width, height, channels, bits;
  int32_t jpeg;
};

ESPORTA void *lumen_raw_open(ReadAt read, void *context, int64_t length, int32_t *error)
{
  *error = 0;
  try
  {
    std::unique_ptr<Photo> photo(new Photo(read, context, length));
    // Un file guasto può dichiarare misure assurde: oltre questo limite si rinuncia.
    photo->raw.imgdata.rawparams.max_raw_memory_mb = 1500;
    *error = photo->raw.open_datastream(&photo->stream);
    if (*error != LIBRAW_SUCCESS) return nullptr;
    // Il taglio scelto sulla fotocamera, per esempio 16:9: l'anteprima nel file lo segue.
    photo->whole = photo->raw.imgdata.sizes;
    photo->raw.adjust_to_raw_inset_crop(3, 0.5f);
    return photo.release();
  }
  catch (...) { *error = LIBRAW_UNSPECIFIED_ERROR; return nullptr; }
}

ESPORTA void lumen_raw_info(void *handle, RawInfo *info)
{
  auto &d = static_cast<Photo *>(handle)->raw.imgdata;
  memset(info, 0, sizeof *info);
  // Alcuni sensori hanno pixel non quadrati o disposti in diagonale: queste sono le misure della foto sviluppata.
  double width = d.sizes.width, height = d.sizes.height, aspect = d.sizes.pixel_aspect;
  if (int side = static_cast<Photo *>(handle)->raw.is_fuji_rotated())
  {
    width = side / sqrt(0.5);
    height = (height - side) / sqrt(0.5);
  }
  else if (aspect > 1.005) width = int(width * aspect + 0.5);
  else if (aspect > 0 && aspect < 0.995) height = int(height / aspect + 0.5);
  info->width = int32_t(width);
  info->height = int32_t(height);
  info->flip = d.sizes.flip;
  if (d.other.timestamp > 0)
  {
    tm when = {};
#ifdef _WIN32
    if (localtime_s(&when, &d.other.timestamp) == 0)
#else
    if (localtime_r(&d.other.timestamp, &when))
#endif
    {
      info->year = when.tm_year + 1900; info->month = when.tm_mon + 1; info->day = when.tm_mday;
      info->hour = when.tm_hour; info->minute = when.tm_min; info->second = when.tm_sec;
    }
  }
  info->iso = d.other.iso_speed; info->exposure = d.other.shutter; info->aperture = d.other.aperture; info->focal = d.other.focal_len;
  snprintf(info->make, sizeof info->make, "%s", d.idata.make);
  snprintf(info->model, sizeof info->model, "%s", d.idata.model);
  snprintf(info->lens, sizeof info->lens, "%s", d.lens.Lens[0] ? d.lens.Lens : d.lens.makernotes.Lens);
}

// L'anteprima più grande che la fotocamera ha messo nel file. I dati valgono fino alla chiusura.
ESPORTA int32_t lumen_raw_preview(void *handle, RawImage *out)
{
  memset(out, 0, sizeof *out);
  try
  {
    auto &raw = static_cast<Photo *>(handle)->raw;
    auto &list = raw.imgdata.thumbs_list;
    int best = -1;
    INT64 most = 0;
    for (int i = 0; i < list.thumbcount && i < LIBRAW_THUMBNAIL_MAXCOUNT; i++)
    {
      auto &t = list.thumblist[i];
      INT64 area = INT64(t.twidth) * t.theight;
      if (t.tformat == LIBRAW_INTERNAL_THUMBNAIL_JPEG && area == 0) area = t.tlength;
      if (t.tformat != LIBRAW_INTERNAL_THUMBNAIL_JPEG && t.tformat != LIBRAW_INTERNAL_THUMBNAIL_PPM) continue;
      if (area > most) { most = area; best = i; }
    }
    int error = best >= 0 ? raw.unpack_thumb_ex(best) : raw.unpack_thumb();
    if (error != LIBRAW_SUCCESS) return error;
    auto &t = raw.imgdata.thumbnail;
    if (t.tformat != LIBRAW_THUMBNAIL_JPEG && t.tformat != LIBRAW_THUMBNAIL_BITMAP) return LIBRAW_UNSUPPORTED_THUMBNAIL;
    out->data = t.thumb; out->length = t.tlength;
    out->width = t.twidth; out->height = t.theight;
    out->channels = t.tcolors; out->bits = 8;
    out->jpeg = t.tformat == LIBRAW_THUMBNAIL_JPEG;
    return 0;
  }
  catch (...) { return LIBRAW_UNSPECIFIED_ERROR; }
}

// Sviluppa la foto: RGB a 16 bit, colori sRGB, prima della rotazione. "half" la dà a metà misura, molto più in fretta.
ESPORTA int32_t lumen_raw_develop(void *handle, int32_t half, int32_t brighten, RawImage *out)
{
  memset(out, 0, sizeof *out);
  try
  {
    auto *photo = static_cast<Photo *>(handle);
    auto &raw = photo->raw;
    auto &p = raw.imgdata.params;
    p.half_size = half;
    p.use_camera_wb = 1;
    p.output_color = 1;
    p.output_bps = 16;
    p.gamm[0] = 1 / 2.4; p.gamm[1] = 12.92;
    p.no_auto_bright = !brighten;
    p.user_qual = 2;
    p.user_flip = 0;
    // Il taglio va rimesso dopo la lettura: alcuni formati Sony, già tagliati, perderebbero le ultime righe.
    raw.imgdata.sizes = photo->whole;
    int error = raw.unpack();
    raw.adjust_to_raw_inset_crop(3, 0.5f);
    if (error == LIBRAW_SUCCESS) error = raw.dcraw_process();
    if (error == LIBRAW_SUCCESS) photo->image = raw.dcraw_make_mem_image(&error);
    if (error != LIBRAW_SUCCESS || !photo->image) return error ? error : LIBRAW_UNSPECIFIED_ERROR;
    auto *i = photo->image;
    out->data = i->data; out->length = i->data_size;
    out->width = i->width; out->height = i->height; out->channels = i->colors; out->bits = i->bits;
    // Da qui servono solo i pixel finiti.
    raw.free_image();
    return 0;
  }
  catch (...) { return LIBRAW_UNSPECIFIED_ERROR; }
}

ESPORTA void lumen_raw_close(void *handle) { delete static_cast<Photo *>(handle); }
