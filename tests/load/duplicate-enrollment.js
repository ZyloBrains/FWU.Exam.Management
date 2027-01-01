// Readiness audit (DATA-1): part of the load-test kit (see README.md).
// Concurrency check for "no duplicate enrollment", against the SYNTHETIC load-test database only.
//
// USERS staff sessions each open the batch-enrollment form, wait for the same wall-clock
// instant, then submit the SAME students for the SAME semester. Afterwards count the
// duplicates in the database (query in README.md).
//
//   k6 run -e LT_PASSWORD=... -e SEMESTER_INSTANCE=12 -e ADMISSIONS=101,102,103 -e USERS=10 duplicate-enrollment.js
import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter } from 'k6/metrics';

const BASE = __ENV.BASE || 'https://localhost:7443';
const PASSWORD = __ENV.LT_PASSWORD;
const USERS = parseInt(__ENV.USERS || '10', 10);
const SEMESTER_INSTANCE = __ENV.SEMESTER_INSTANCE;
const ADMISSIONS = (__ENV.ADMISSIONS || '').split(',').filter(Boolean);
const T = '/tenant/OCE';

const accepted = new Counter('enrol_posts_accepted');   // 302 back to the form: the app took the request
const rejected = new Counter('enrol_posts_rejected');   // anything else (for example a 500 from a unique index)

export const options = {
  insecureSkipTLSVerify: true,
  scenarios: { race: { executor: 'per-vu-iterations', vus: USERS, iterations: 1, maxDuration: '3m' } },
};

// Everyone submits at the same moment, 25 s from now: time to sign in and open the form.
export function setup() {
  if (!PASSWORD || !SEMESTER_INSTANCE || ADMISSIONS.length === 0) throw new Error('Set LT_PASSWORD, SEMESTER_INSTANCE and ADMISSIONS.');
  return { fireAt: Date.now() + 25000 };
}

const token = (html) => {
  const m = html ? html.match(/name="__RequestVerificationToken" type="hidden" value="([^"]+)"/) : null;
  return m ? m[1] : '';
};

export default function (data) {
  // The ten synthetic super admins, one per session.
  const user = `ltsuper${((__VU - 1) % 10) + 1}@loadtest.invalid`;
  const loginPage = http.get(`${BASE}/Identity/Account/Login`);
  const login = http.post(`${BASE}/Identity/Account/Login`,
    { 'Input.EmailOrRegNumber': user, 'Input.Password': PASSWORD, 'Input.RememberMe': 'false', __RequestVerificationToken: token(loginPage.body) },
    { redirects: 0 });
  if (!check(login, { 'signed in': (r) => r.status === 302 })) return;

  const form = http.get(`${BASE}${T}/Students/SemesterEnrollments/BatchCreate`);
  const formToken = token(form.body);
  if (!check(form, { 'form opened': (r) => r.status === 200 && formToken !== '' })) return;

  // k6 sends an array value as repeated fields, which is what the form posts.
  const body = { __RequestVerificationToken: formToken, semesterId: SEMESTER_INSTANCE, enrollAction: 'selected', admissionIds: ADMISSIONS };

  const wait = (data.fireAt - Date.now()) / 1000;
  if (wait > 0) sleep(wait);

  const res = http.post(`${BASE}${T}/Students/SemesterEnrollments/BatchCreate`, body, { redirects: 0 });
  if (res.status === 302) accepted.add(1); else rejected.add(1);
  console.log(`vu ${__VU}: status ${res.status}`);
}
