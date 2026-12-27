// Cloudflare's static assets ignore Range. Safari checks the first two bytes before playing.
export default {
  async fetch(request, env) {
    const asset = await env.ASSETS.fetch(request);
    if (asset.status !== 200 || asset.headers.get('Content-Type') !== 'video/mp4') return asset;

    const headers = new Headers(asset.headers);
    headers.set('Accept-Ranges', 'bytes');
    const range = /^bytes=(\d*)-(\d*)$/i.exec(request.headers.get('Range') ?? '');
    const ifRange = request.headers.get('If-Range');
    if (request.method !== 'GET' || !range || (!range[1] && !range[2]) || (ifRange && ifRange !== headers.get('ETag'))) {
      return new Response(asset.body, { headers });
    }

    const [, from, to] = range;
    // The assets binding doesn't expose Content-Length for this bundled clip.
    const bytes = await asset.bytes();
    const size = bytes.length;
    const start = from ? Number(from) : Math.max(0, size - Number(to));
    const end = from && to ? Math.min(Number(to), size - 1) : size - 1;
    if (start > end) {
      return new Response(null, { status: 416, headers: { 'Content-Range': `bytes */${size}` } });
    }

    headers.set('Content-Range', `bytes ${start}-${end}/${size}`);
    return new Response(bytes.subarray(start, end + 1), { status: 206, headers });
  },
};
