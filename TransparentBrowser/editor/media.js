import { $, source, info, fail, send } from './fw3.js';
try {
  const { name } = await info();
  document.title = $('naam').textContent = name;
  const sound = /\.(mp3|m4a|aac|og[ag]|opus|wav|flac|wma|mka)$/i.test(name), player = document.createElement(sound ? 'audio' : 'video');
  player.controls = true; player.src = source; player.style.cssText = sound ? 'width:min(700px,90%)' : 'max-width:100%;max-height:100%';
  document.querySelector('main').append(player);
  player.onerror = () => { fail('De browser kan dit formaat niet afspelen.'); send({ pdf: 'media', waarde: 'onbekend' }); };
  // Video zonder beeld: geluid lukt, maar het beeldformaat kent de motor niet.
  player.onloadedmetadata = () => { if (!sound && !player.videoWidth) send({ pdf: 'media', waarde: 'geenbeeld' }); };
  for (const button of document.querySelectorAll('[data-stap]')) button.onclick = () => { player.currentTime += Number(button.dataset.stap); };
  $('snelheid').onchange = e => { player.playbackRate = Number(e.target.value); };
  $('mini').hidden = sound; $('mini').onclick = () => document.pictureInPictureElement ? document.exitPictureInPicture() : player.requestPictureInPicture().catch(() => { });
  player.play().catch(() => { });
} catch (error) { fail(error); }
