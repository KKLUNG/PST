// 到府收件：列印收件清單 (見 Components/Pages/Pickup/PickupList.razor)
window.pickup = {
    // 等瀏覽器完成畫面更新後再開啟列印，且不讓列印視窗卡住伺服器端的呼叫
    print: () => requestAnimationFrame(() => setTimeout(() => window.print(), 0)),
};
