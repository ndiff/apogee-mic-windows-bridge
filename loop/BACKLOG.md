# Backlog

| id | milestone | task | depends_on | status | acceptance | evidence |
|---|---|---|---|---|---|---|
| M0-1 | M0 | 鑾峰緱 C 鍙傝€冩瀯寤轰笌 weights_blob.bin锛坺ig cc / MSYS2 / 鍏朵粬锛?| 鈥?| pending | 鍙傝€?exe 鍙繍琛屽苟浜у嚭杈撳嚭 | |
| M0-2 | M0 | 鍑嗗榛勯噾鍚戦噺锛堝惈鍣闊炽€佺函鍣０銆侀潤闊炽€佹壂棰戯級骞惰褰曞搱甯?| M0-1 | pending | Rnnoise/testdata/ 鏈夋枃浠朵笌 SHA256SUMS | |
| M1-1 | M1 | 鍐?tools/rnnoise_pack.py锛岀敓鎴?standard锛堝強鍙€?little锛塨lob | 鈥?| pending | 鏁扮粍灏哄/鍝堝笇涓庡ご鏂囦欢涓€鑷?| |
| M1-2 | M1 | RnnoiseModel.cs 鍔犺浇鍐呭祵 blob 骞舵牎楠?| M1-1 | pending | 鍔犺浇娴嬭瘯閫氳繃銆佹崯鍧忔枃浠惰鎷?| |
| M2-1 | M2 | 绉绘 FFT銆丳itch銆乀ables銆乂ec | 鈥?| pending | FFT 瀵?DFT 璇樊 < 1e-5 | |
| M2-2 | M2 | 绉绘 RNN 鍓嶅悜锛坈onv1/conv2/GRU/dense锛?| M2-1, M1-2 | pending | 鍒嗗眰杈撳嚭瀵?C 鍙傝€冨湪瀹瑰樊鍐?| |
| M2-3 | M2 | 绉绘 denoise.c 鐘舵€佹満涓?DenoiseStage | M2-2 | pending | 鍗曞厓娴嬭瘯閫氳繃銆佹棤瓒婄晫/NaN | |
| M3-1 | M3 | 绔埌绔绾垮姣旀墍鏈夐粍閲戝悜閲?| M0-2, M2-3 | pending | 婊¤冻璁捐 搂4.4 瀹瑰樊 | |
| M3-2 | M3 | 绂荤嚎鎬ц兘涓庣ǔ瀹氭€э紙鑰楁椂銆佸浣嶃€侀甯у欢杩熴€侀潤闊虫嵎寰勶級 | M3-1 | pending | 骞冲潎 < 3 ms/甯э紝鍏ㄩ儴鐢ㄤ緥閫氳繃 | |
| M4-1 | M4 | 娓叉煋寰幆鎺ュ叆銆佽彍鍗曞紑鍏炽€佺姸鎬佽緭鍑恒€乥uild.ps1 | M3-2 | pending | 鏋勫缓鎴愬姛锛屽崟 exe | |
| M4-2 | M4 | 鏃佽矾閫愪綅涓€鑷?+ 鍒囨崲/娆犺浇/96k/48k/闈?48k 娴嬭瘯 | M4-1 | pending | 褰曞埗瀵规瘮涓庣敤渚嬪叏閮ㄩ€氳繃 | |
| M4-3 | M4 | --selftest 30 绋冲畾鎬т笌 CPU 瀹炴祴 | M4-2 | pending | 鏃犳柊澧為敊璇寘锛孋PU 鏈夎褰?| |
| M5-1 | M5 | 鐜板満褰曞埗瀵规瘮锛堥檷鍣叧/寮€锛変笌鎸囨爣鎶ュ憡 | M4-3 | pending | 搴曞櫔涓嬮檷銆佽闊虫甯搞€佹棤鏂祦 | |
| M5-2 | M5 | 鐙珛瀹℃煡锛圙limmer锛変笌闂淇 | M5-1 | pending | 瀹℃煡 PASS 鎴栭棶棰樺凡淇澶嶉獙 | |
| M6-1 | M6 | README/TECHNICAL/CHANGELOG/NOTICE/鐗堟湰鍙?| M5-2 | pending | 鏂囨。涓庡疄鐜颁竴鑷?| |
| M6-2 | M6 | 鏈€缁堝叏閲忓洖褰掍笌鏈€缁堟姤鍛?| M6-1 | pending | 鍏ㄩ儴闂ㄧ PASS锛屽伐浣滃尯骞插噣 | |








