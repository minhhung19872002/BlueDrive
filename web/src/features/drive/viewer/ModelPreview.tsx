import { useEffect, useRef, useState } from 'react'
import { Result, Spin } from 'antd'
import { useTranslation } from 'react-i18next'
import * as THREE from 'three'
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js'
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js'
import { OBJLoader } from 'three/examples/jsm/loaders/OBJLoader.js'
import { STLLoader } from 'three/examples/jsm/loaders/STLLoader.js'

/** OneDrive's 3D preview (OD-124): a glTF/GLB, STL or OBJ model to turn and zoom with the mouse or fingers. Loaded only when opened. */
export default function ModelPreview({ src, name }: { src: string; name: string }) {
  const { t } = useTranslation()
  const host = useRef<HTMLDivElement>(null)
  const [state, setState] = useState<'loading' | 'ready' | 'failed'>('loading')

  useEffect(() => {
    const el = host.current
    if (!el) return
    let alive = true
    const renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true })
    renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2))
    renderer.outputColorSpace = THREE.SRGBColorSpace
    el.appendChild(renderer.domElement)
    renderer.domElement.setAttribute('role', 'img')
    renderer.domElement.setAttribute('aria-label', name)

    const scene = new THREE.Scene()
    scene.add(new THREE.HemisphereLight(0xffffff, 0x444444, 2.2))
    const sun = new THREE.DirectionalLight(0xffffff, 1.6)
    sun.position.set(3, 5, 4)
    scene.add(sun)
    const camera = new THREE.PerspectiveCamera(45, 1, 0.01, 1000)
    const controls = new OrbitControls(camera, renderer.domElement)
    controls.enableDamping = true

    const resize = () => {
      const w = el.clientWidth || 1
      const h = el.clientHeight || 1
      renderer.setSize(w, h)
      camera.aspect = w / h
      camera.updateProjectionMatrix()
    }
    const observer = new ResizeObserver(resize)
    observer.observe(el)
    resize()

    const show = (object: THREE.Object3D) => {
      if (!alive) return
      // Centre the model and step back until it fits the view.
      const box = new THREE.Box3().setFromObject(object)
      const size = box.getSize(new THREE.Vector3()).length() || 1
      object.position.sub(box.getCenter(new THREE.Vector3()))
      scene.add(object)
      camera.near = size / 100
      camera.far = size * 100
      camera.position.set(size * 0.6, size * 0.45, size * 0.9)
      camera.updateProjectionMatrix()
      controls.target.set(0, 0, 0)
      controls.update()
      setState('ready')
    }
    const material = new THREE.MeshStandardMaterial({ color: 0xb8c4d6, metalness: 0.1, roughness: 0.6 })
    const failed = () => alive && setState('failed')
    const ext = name.toLowerCase().split('.').pop()
    if (ext === 'stl')
      new STLLoader().load(src, (geometry) => {
        geometry.computeVertexNormals()
        show(new THREE.Mesh(geometry, material))
      }, undefined, failed)
    else if (ext === 'obj')
      new OBJLoader().load(src, (group) => {
        group.traverse((o) => {
          if (o instanceof THREE.Mesh && !(o.material as THREE.Material | undefined)) o.material = material
        })
        show(group)
      }, undefined, failed)
    else new GLTFLoader().load(src, (gltf) => show(gltf.scene), undefined, failed)

    let frame = 0
    const tick = () => {
      frame = requestAnimationFrame(tick)
      controls.update()
      renderer.render(scene, camera)
    }
    tick()

    return () => {
      alive = false
      cancelAnimationFrame(frame)
      observer.disconnect()
      controls.dispose()
      scene.traverse((o) => {
        if (o instanceof THREE.Mesh) {
          o.geometry.dispose()
          ;(Array.isArray(o.material) ? o.material : [o.material]).forEach((m: THREE.Material) => m.dispose())
        }
      })
      material.dispose()
      renderer.dispose()
      renderer.domElement.remove()
    }
  }, [src, name])

  return (
    <div className="bd-media-model">
      <div ref={host} className="bd-media-model-canvas" />
      {state === 'loading' && <Spin className="bd-media-model-status" />}
      {state === 'failed' && <Result className="bd-media-model-status" status="warning" subTitle={t('viewer.modelFailed')} />}
      {state === 'ready' && <div className="bd-media-model-hint">{t('viewer.modelHint')}</div>}
    </div>
  )
}
