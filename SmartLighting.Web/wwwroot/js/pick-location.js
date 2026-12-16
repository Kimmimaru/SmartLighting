(() => {
    const picker = document.getElementById("geoPicker");
    if (!picker || !window.L) return;
    const latitude = document.getElementById("Latitude"), longitude = document.getElementById("Longitude");
    let map, marker;
    function draw() {
        const point = streets.point({assignmentId:1, lat:latitude.value, lon:longitude.value});
        marker?.remove();
        if (point) {
            map.setView(point,17);
            marker = L.circleMarker(point,{radius:7}).addTo(map);
        } else map.setView([50.44,30.52],12);
    }
    picker.addEventListener("toggle", () => {
        if (!picker.open) return;
        if (!map) {
            map = L.map("pickLocation",{scrollWheelZoom:false, maxZoom:19});
            streets.attach(map,document.getElementById("pickWarning"));
            map.on("click",e => {
                const pos = e.latlng.wrap();
                latitude.value = pos.lat.toFixed(6);
                longitude.value = pos.lng.toFixed(6);
                document.getElementById("LocationSource").value = "Manual";
                draw();
            });
            for (const field of [latitude,longitude]) field.addEventListener("change",draw);
        }
        map.invalidateSize();
        draw();
    });
})();
