const PRODUCT_ID='1jyQDRFLHo-Jzg1WAPyTQg==';
async function verifyKey(key,{request=fetch,now=Date.now()}={}) {
  if(typeof key!=='string' || !/^[A-Za-z0-9-]{16,128}$/.test(key.trim())) throw Error('Enter the license key from your Gumroad receipt.');
  let response,data;
  try {
    response=await request('https://api.gumroad.com/v2/licenses/verify',{method:'POST',redirect:'error',
      headers:{'Content-Type':'application/x-www-form-urlencoded'},
      body:new URLSearchParams({product_id:PRODUCT_ID,license_key:key.trim(),increment_uses_count:'false'}),signal:AbortSignal.timeout(15000)});
    if(response.status===429 || response.status>=500) throw Error('unavailable');
    data=await response.json();
  } catch {throw Error('Gumroad could not be reached. Check your connection and try again.');}
  const p=data.purchase;
  if(!response.ok || data.success!==true || !p || p.product_id!==PRODUCT_ID) throw Error('This key is not valid for Ather2D.');
  if(p.refunded || p.chargebacked || (p.disputed && !p.dispute_won)) throw Error('This purchase has been refunded or disputed. Contact the seller through Gumroad.');
  if(['subscription_ended_at','subscription_cancelled_at','subscription_failed_at'].some(k=>p[k] && (!Number.isFinite(Date.parse(p[k])) || Date.parse(p[k])<=now)))
    throw Error('This subscription is no longer active. Check your Gumroad receipt.');
  // Do not retain the key, email, sale ID, or the API's purchase payload.
  return {verified:true};
}
class PurchaseSession {
  constructor(){this.expires=0;}
  async verify(key,options){this.expires=0;await verifyKey(key,options);this.expires=Date.now()+60*60*1000;return this.state();}
  state(){return {verified:Date.now()<this.expires};}
  require(){if(!this.state().verified) throw Error('Verify your Ather2D Gumroad key before preparing or installing. Verification lasts one hour in this session.');}
}
module.exports={PRODUCT_ID,verifyKey,PurchaseSession};
