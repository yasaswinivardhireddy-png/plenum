import { vi } from 'vitest';

interface Call {
  route: string;
  query: URLSearchParams;
  headers: Headers;
  body: unknown;
}

type Handler = (call: Call) => unknown;

export function problem(status: number, detail: string) {
  const body = { type: 'about:blank', title: 'Problem', status, detail, traceId: 'test' };
  return new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/problem+json' } });
}

/**
 * Replaces `fetch`. A route is for example "GET /zones", and its answer is JSON data, a `Response`, or a function that
 * returns one of them. Routes can be changed during a test.
 */
export function fakeApi(routes: Record<string, unknown>) {
  const calls: Call[] = [];

  vi.stubGlobal('fetch', async (request: Request) => {
    const url = new URL(request.url);
    const call: Call = {
      route: `${request.method} ${url.pathname.replace('/api/v1', '')}`,
      query: url.searchParams,
      headers: request.headers,
      body: request.body ? await request.json() : undefined,
    };
    calls.push(call);

    const route = routes[call.route];
    const answer: unknown = typeof route === 'function' ? await (route as Handler)(call) : route;
    if (answer instanceof Response) return answer.clone();
    if (answer === undefined) return problem(404, `The test has no answer for ${call.route}`);
    return Response.json(answer);
  });

  return {
    routes,
    callsTo: (route: string) => calls.filter((call) => call.route === route),
  };
}
