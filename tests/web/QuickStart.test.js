import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'
import QuickStart from '../../src_assets/common/assets/web/QuickStart.vue'
vi.mock("../../src_assets/common/assets/web/Navbar.vue", () => ({ default: {template: "<div />"} }))

const t = (key, values) => key + (values ? JSON.stringify(values) : '')
const client = { uuid: 'first', name: 'Family', enabled: true, fingerprint: 'AA' }
const pending = { id: 'pending', name: 'Kit', address: '192.168.1.8', fingerprint: 'BB' }
let wrapper
async function start(clients = [], requests = [], apps = [{name:'Desktop'}]) {
  vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval', 'setTimeout', 'clearTimeout'] })
  vi.stubGlobal('fetch', vi.fn(async (url, opts = {}) => {
    if (url === './api/apps') return Response.json({ apps })
    if (url === './api/clients/list') return Response.json({
      status: true, host_name: 'Studio', host_port: 48001, lan_addresses: ['192.168.1.4'], named_certs: clients,
    })
    if (url === './api/csrf-token') return Response.json({ csrf_token: 'fresh' })
    if (url === './api/pin' && opts.method === 'POST') return Response.json({ status: true })
    if (url === './api/pin') return Response.json({ pairings: requests })
    throw new Error(url)
  }))
  wrapper = mount(QuickStart, {global: { mocks: { $t: t }, provide: { i18n: { t } }, stubs: { RouterLink: true } }})
  await flushPromises()
}

afterEach(() => {
  wrapper?.unmount()
  vi.useRealTimers()
  vi.unstubAllGlobals()
})

describe('WarpU Home setup', () => {
  it('shows manual connection hints and changes advice without changing the host', async () => {
    await start()
    expect(wrapper.text()).toContain('192.168.1.4:48001')
    expect(wrapper.text()).toContain('Studio')
    expect(wrapper.text()).toContain('setup.wait')
    await wrapper.findAll('.choice')[1].trigger('click')
    expect(wrapper.text()).toContain('7 Mbps')
    expect(fetch.mock.calls.some(([,opts]) => opts?.method === 'POST')).toBe(false)
  })

  it('shows enabled clients without polling and handles a missing Desktop', async () => {
    await start([client, {...client, uuid:'second', name:'Off', enabled:false}], [], [])
    expect(wrapper.text()).toContain('Family')
    expect(wrapper.text()).not.toContain('Off')
    expect(wrapper.text()).toContain('setup.noDesktop')
    expect(wrapper.find('form').exists()).toBe(false)
    expect(vi.getTimerCount()).toBe(0)
    await wrapper.get('header button').trigger('click')
    expect(wrapper.text()).toContain('setup.wait')
  })

  it('requires a matching enabled certificate and never repeats a PIN', async () => {
    const clients = []
    await start(clients, [pending])
    expect(wrapper.get('#name-input').element.value).toBe('Wii U')
    await wrapper.get('#pin-input').setValue('0123')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(wrapper.text()).toContain('setup.verifying')
    clients.push(client)
    await vi.advanceTimersByTimeAsync(1000)
    await flushPromises()
    expect(wrapper.text()).not.toContain('setup.confirmed')
    clients.push({...client, uuid: 'other', fingerprint:'BB', name:'Wii U'})
    await vi.advanceTimersByTimeAsync(1000)
    await flushPromises()
    expect(wrapper.text()).toContain('setup.confirmed')
    expect(fetch.mock.calls.filter(([,opts]) => opts?.method === 'POST')).toHaveLength(1)
    expect(vi.getTimerCount()).toBe(0)
  })

  it('does not claim success when a fingerprint is missing', async () => {
    await start([], [{...pending, fingerprint:''}])
    await wrapper.get('#pin-input').setValue('0123')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(wrapper.text()).toContain('setup.expired')
    expect(wrapper.text()).not.toContain('setup.confirmed')
  })

  it('clears digits if the request changes while the user is typing', async () => {
    const requests = [pending]
    await start([], requests)
    await wrapper.get('#pin-input').setValue('0123')
    requests[0] = {...pending, id:'other'}
    await vi.advanceTimersByTimeAsync(2000)
    await flushPromises()
    expect(wrapper.get('#pin-input').element.value).toBe('')
  })
})
