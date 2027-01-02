// Published package READMEs link to the old address and cannot be changed. The comparison is
// exact because pull request previews are served from other workers.dev host names.
const oldHost = "kiji-docs.zzzkan.workers.dev";

export default {
  fetch(request, env) {
    const url = new URL(request.url);
    if (url.hostname !== oldHost) {
      return env.ASSETS.fetch(request);
    }

    return Response.redirect(`https://kiji.zzzkan.me${url.pathname}${url.search}`, 301);
  },
};
